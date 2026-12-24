using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Primitives;

namespace DotBlaze;

/// <summary>
/// Middleware "csrf" (in the <c>web</c> group): unsafe requests (POST, PUT, PATCH, DELETE) must come from the
/// application's own pages. The browser says so in the <c>Sec-Fetch-Site</c> header, or the request carries a valid antiforgery
/// token, in the <c>__RequestVerificationToken</c> field or the <c>RequestVerificationToken</c> header. Otherwise <c>419</c>.
/// Actions or controllers with <c>[IgnoreAntiforgeryToken]</c> are not checked.
/// </summary>
public sealed class ValidateCsrfToken(IAntiforgery antiforgery) : IRouteMiddleware
{
    public async Task Handle(HttpContext context, Func<Task> next)
    {
        var method = context.Request.Method;
        var safe = HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method) || HttpMethods.IsTrace(method);
        var ignored = context.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.ViewFeatures.IAntiforgeryPolicy>()
            is Microsoft.AspNetCore.Mvc.IgnoreAntiforgeryTokenAttribute;
        if (safe || ignored || await RequestForgery.Check(context, antiforgery) is not { } error)
        {
            await next();
            return;
        }

        await ExceptionHandler.WriteError(context, error);
    }
}

/// <summary>API cookie authentication needs CSRF too; bearer-only and anonymous requests do not.</summary>
public sealed class ValidateApiCsrfToken(IAntiforgery antiforgery) : IRouteMiddleware
{
    public Task Handle(HttpContext context, Func<Task> next) =>
        context.RequestServices.GetRequiredService<AuthManager>().AnySessionUser
            ? new ValidateCsrfToken(antiforgery).Handle(context, next)
            : next();
}

/// <summary>
/// Middleware "trim-strings" (in the <c>web</c> and <c>api</c> groups): trims whitespace from query string values, form
/// fields, and string values in a JSON body, like Laravel's TrimStrings. Password fields are left alone; add more with
/// <see cref="Except"/>.
/// </summary>
public sealed class TrimStrings : IRouteMiddleware
{
    static readonly HashSet<string> except = new(StringComparer.OrdinalIgnoreCase) { "password", "password_confirmation", "current_password" };

    /// <summary>Fields that are not trimmed, by name (snake_case or PascalCase): <c>TrimStrings.Except("signature")</c>.</summary>
    public static void Except(params string[] fields)
    {
        lock (except) except.UnionWith(fields.Select(Normalize));
    }

    // "Password", "password", "user[Password]", and "user.password" all match "password".
    static string Normalize(string field)
    {
        var last = field.TrimEnd(']').Split('.', '[').Last();
        return Naming.Snake(last);
    }

    static bool Skip(string field) => except.Contains(Normalize(field));

    static StringValues Trim(string field, StringValues values) =>
        Skip(field) ? values : new StringValues([.. values.Select(v => v?.Trim())]);

    public async Task Handle(HttpContext context, Func<Task> next)
    {
        var request = context.Request;
        if (request.Query.Count > 0)
            request.Query = new QueryCollection(request.Query.ToDictionary(q => q.Key, q => Trim(q.Key, q.Value)));

        if (request.HasFormContentType)
        {
            var form = await request.ReadFormAsync();
            request.Form = new FormCollection(form.ToDictionary(f => f.Key, f => Trim(f.Key, f.Value)), form.Files);
        }
        else if (request.HasJsonContentType() && request.Body.CanRead)
        {
            using var reader = new StreamReader(request.Body, Encoding.UTF8, leaveOpen: true);
            var body = await reader.ReadToEndAsync();
            JsonNode? json = null;
            try { json = body.Length > 0 ? JsonNode.Parse(body) : null; }
            catch (JsonException) { }   // invalid JSON: leave it for model binding to report
            var bytes = Encoding.UTF8.GetBytes(json is null ? body : TrimJson(json, null)?.ToJsonString() ?? "null");
            request.Body = new MemoryStream(bytes);
            request.ContentLength = bytes.Length;
        }

        await next();
    }

    static JsonNode? TrimJson(JsonNode? node, string? field)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, value) in obj.ToList()) obj[key] = TrimJson(value?.DeepClone(), key);
                return obj;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++) array[i] = TrimJson(array[i]?.DeepClone(), field);
                return array;
            case JsonValue value when value.GetValueKind() == JsonValueKind.String && (field is null || !Skip(field)):
                return JsonValue.Create(value.GetValue<string>().Trim());
            default:
                return node;
        }
    }
}

/// <summary>
/// Middleware "throttle": Laravel's request rate limiting.
/// <list type="bullet">
/// <item><c>throttle:60,1</c>: 60 requests per 1 minute, per user (or IP address for guests). An optional third
/// parameter is a key prefix (<c>throttle:10,1,uploads</c>); without one, every unnamed throttle shares the count, like Laravel.</item>
/// <item><c>throttle:uploads</c>: the limiter registered with <see cref="RateLimiter.For"/>.</item>
/// </list>
/// Over the limit: <c>429</c> with <c>Retry-After</c>. Every response gets <c>X-RateLimit-Limit</c> and <c>X-RateLimit-Remaining</c>.
/// </summary>
public sealed class ThrottleRequests : IParameterizedRouteMiddleware
{
    public async Task Handle(HttpContext context, Func<Task> next, string[] parameters)
    {
        if (parameters.Length == 0) throw new InvalidOperationException("The throttle middleware needs parameters, e.g. throttle:60,1 or throttle:api.");

        Limit limit;
        string key;
        if (int.TryParse(parameters[0], out var maxAttempts))
        {
            var minutes = parameters.Length > 1 && double.TryParse(parameters[1], System.Globalization.CultureInfo.InvariantCulture, out var m) ? m : 1;
            limit = new Limit(maxAttempts, (int)Math.Ceiling(minutes * 60));
            key = "throttle:" + (parameters.Length > 2 ? parameters[2] + ":" : "") + Signature(context);
        }
        else
        {
            var name = parameters[0];
            var resolved = RateLimiter.Limiter(name)?.Invoke(context)
                ?? throw new InvalidOperationException($"Rate limiter '{name}' is not defined. Define it with RateLimiter.For(\"{name}\", ...).");
            if (resolved.Unlimited) { await next(); return; }
            limit = resolved;
            key = $"throttle:{name}:{limit.Key ?? Signature(context)}";
        }

        if (await RateLimiter.TooManyAttempts(key, limit.MaxAttempts))
        {
            var retryAfter = await RateLimiter.AvailableIn(key);
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            context.Response.Headers.RetryAfter = retryAfter.ToString();
            context.Response.Headers["X-RateLimit-Limit"] = limit.MaxAttempts.ToString();
            context.Response.Headers["X-RateLimit-Remaining"] = "0";
            context.Response.Headers["X-RateLimit-Reset"] = Date.UtcNow.AddSeconds(retryAfter).ToUnixTimeSeconds().ToString();
            if (limit.Response is { } custom) { await custom(context); return; }
            await ExceptionHandler.WriteError(context, new HttpException(429, "Too Many Attempts."));
            return;
        }

        var hits = await RateLimiter.Hit(key, limit.DecaySeconds);
        context.Response.Headers["X-RateLimit-Limit"] = limit.MaxAttempts.ToString();
        context.Response.Headers["X-RateLimit-Remaining"] = Math.Max(0, limit.MaxAttempts - hits).ToString();
        await next();
    }

    /// <summary>The logged-in user's id, or the client's IP address.</summary>
    internal static string Signature(HttpContext context) =>
        Auth.Id() is { } id ? "user:" + id : "ip:" + context.Connection.RemoteIpAddress;
}

/// <summary>A rate limit for a named limiter: <c>Limit.PerMinute(60).By(userId)</c>.</summary>
public sealed record Limit(int MaxAttempts, int DecaySeconds)
{
    /// <summary>The key the attempts are counted under (default: the user's id, or the IP address).</summary>
    public string? Key { get; init; }
    public bool Unlimited { get; init; }
    internal Func<HttpContext, Task>? Response { get; init; }

    public static Limit PerSecond(int maxAttempts, int seconds = 1) => new(maxAttempts, seconds);
    public static Limit PerMinute(int maxAttempts) => new(maxAttempts, 60);
    public static Limit PerMinutes(int minutes, int maxAttempts) => new(maxAttempts, minutes * 60);
    public static Limit PerHour(int maxAttempts, int hours = 1) => new(maxAttempts, hours * 3600);
    public static Limit PerDay(int maxAttempts, int days = 1) => new(maxAttempts, days * 86400);
    public static Limit None() => new(int.MaxValue, 60) { Unlimited = true };

    /// <summary>Count per this key, e.g. the user's id or <c>request.Connection.RemoteIpAddress</c>.</summary>
    public Limit By(object? key) => this with { Key = key?.ToString() };

    /// <summary>Write your own response when the limit is reached (the status is already 429).</summary>
    public Limit WithResponse(Func<HttpContext, Task> response) => this with { Response = response };
}

/// <summary>
/// Middleware "cache.headers": Cache-Control and ETag for GET/HEAD responses, like Laravel's SetCacheHeaders.
/// Directives are separated by semicolons: <c>cache.headers:public;max_age=3600;etag</c>.
/// <c>public</c>, <c>private</c>, <c>no_cache</c>, <c>no_store</c>, <c>must_revalidate</c>, <c>immutable</c>, <c>max_age=N</c>,
/// <c>s_maxage=N</c>; <c>etag</c> adds an ETag from the body and answers <c>304 Not Modified</c> when it matches <c>If-None-Match</c>.
/// </summary>
public sealed class SetCacheHeaders : IParameterizedRouteMiddleware
{
    public async Task Handle(HttpContext context, Func<Task> next, string[] parameters)
    {
        var method = context.Request.Method;
        if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method)) { await next(); return; }

        var directives = string.Join(";", parameters).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var etag = directives.Contains("etag", StringComparer.OrdinalIgnoreCase);
        var cacheControl = string.Join(", ", directives.Where(d => !d.Equals("etag", StringComparison.OrdinalIgnoreCase))
            .Select(d => d.Replace('_', '-').ToLowerInvariant()));

        if (!etag)
        {
            context.Response.OnStarting(() =>
            {
                if (context.Response.StatusCode is >= 200 and < 300 && cacheControl.Length > 0) context.Response.Headers.CacheControl = cacheControl;
                return Task.CompletedTask;
            });
            await next();
            return;
        }

        // The ETag needs the whole body: buffer it.
        var original = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try { await next(); }
        finally { context.Response.Body = original; }

        if (context.Response.StatusCode is >= 200 and < 300)
        {
            if (cacheControl.Length > 0) context.Response.Headers.CacheControl = cacheControl;
            var tag = "\"" + Convert.ToHexString(System.Security.Cryptography.MD5.HashData(buffer.ToArray())).ToLowerInvariant() + "\"";
            context.Response.Headers.ETag = tag;
            if (context.Request.Headers.IfNoneMatch.Any(v => v == tag || v == "W/" + tag))
            {
                context.Response.StatusCode = StatusCodes.Status304NotModified;
                context.Response.ContentLength = null;
                return;
            }
        }
        buffer.Position = 0;
        await buffer.CopyToAsync(original);
    }
}
