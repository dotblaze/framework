using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace DotBlaze;

/// <summary>
/// Laravel's maintenance mode: <c>dotblaze down</c> answers every request with 503 until <c>dotblaze up</c>.
/// The state lives in <c>storage/framework/down</c>, or in the cache with <c>"maintenance": { "driver": "cache" }</c> in
/// <c>config/app.json</c>, so every server sees it.
/// </summary>
public static class Maintenance
{
    static readonly HashSet<string> except = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Paths that keep working during maintenance (a trailing <c>*</c> matches a prefix): <c>Maintenance.Except("/health", "/webhooks/*")</c>.</summary>
    public static void Except(params string[] paths)
    {
        lock (except) except.UnionWith(paths);
    }

    internal static bool IsExcepted(PathString path)
    {
        lock (except)
            return except.Any(p => p.EndsWith('*')
                ? path.Value?.StartsWith(p[..^1], StringComparison.OrdinalIgnoreCase) == true
                : string.Equals(path.Value, p, StringComparison.OrdinalIgnoreCase));
    }

    static MaintenanceStore Store => Facade.Resolve<MaintenanceStore>();

    /// <summary>Is the application down?</summary>
    public static async Task<bool> Active() => await Store.Read() is not null;

    /// <summary>Take the application down (what <c>dotblaze down</c> does).</summary>
    public static Task Down(MaintenanceOptions? options = null) => Store.Write(options ?? new());

    /// <summary>Bring the application back up.</summary>
    public static Task Up() => Store.Delete();
}

/// <summary>How the application answers while it is down.</summary>
public sealed record MaintenanceOptions
{
    /// <summary>Visiting <c>/{Secret}</c> sets a cookie that lets that browser use the site normally.</summary>
    public string? Secret { get; init; }
    /// <summary>Seconds for the <c>Retry-After</c> header.</summary>
    public int? Retry { get; init; }
    /// <summary>Seconds after which the browser reloads the page (<c>Refresh</c> header).</summary>
    public int? Refresh { get; init; }
    /// <summary>Redirect every request here instead (e.g. a status page).</summary>
    public string? Redirect { get; init; }
    public int Status { get; init; } = 503;
    /// <summary>A Razor view to render instead of the built-in page, e.g. <c>"errors/503"</c>.</summary>
    public string? Render { get; init; }
    public long Time { get; init; } = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
}

internal sealed class MaintenanceStore(IConfiguration config, IHostEnvironment environment)
{
    const string CacheKey = "dotblaze:maintenance";

    bool UsesCache => config["app:maintenance:driver"] == "cache";
    string FilePath => Path.Combine(environment.ContentRootPath, "storage", "framework", "down");
    CacheRepository CacheStore => Cache.Store(config["app:maintenance:store"] is { Length: > 0 } s ? s : null);

    public async Task<MaintenanceOptions?> Read()
    {
        if (UsesCache) return await CacheStore.Get<MaintenanceOptions>(CacheKey);
        if (!File.Exists(FilePath)) return null;
        try { return JsonSerializer.Deserialize<MaintenanceOptions>(await File.ReadAllTextAsync(FilePath), JsonSerializerOptions.Web) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException) { return new(); }   // still down, with the defaults
    }

    public async Task Write(MaintenanceOptions options)
    {
        if (UsesCache) { await CacheStore.Forever(CacheKey, options); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        await File.WriteAllTextAsync(FilePath, JsonSerializer.Serialize(options, JsonSerializerOptions.Web));
    }

    public async Task Delete()
    {
        if (UsesCache) await CacheStore.Forget(CacheKey);
        else if (File.Exists(FilePath)) File.Delete(FilePath);
    }
}

/// <summary>The global middleware that answers 503 while the application is down.</summary>
internal static class MaintenanceMiddleware
{
    const string Cookie = ".dotblaze.maintenance";

    public static async Task Handle(HttpContext context, Func<Task> next)
    {
        var options = await context.RequestServices.GetRequiredService<MaintenanceStore>().Read();
        if (options is null || Maintenance.IsExcepted(context.Request.Path)) { await next(); return; }

        var protector = context.RequestServices.GetRequiredService<IDataProtectionProvider>().CreateProtector("DotBlaze.Maintenance").ToTimeLimitedDataProtector();
        if (options.Secret is { Length: > 0 } secret)
        {
            if (context.Request.Path.Value?.TrimStart('/') == secret)
            {
                context.Response.Cookies.Append(Cookie, protector.Protect(secret, TimeSpan.FromHours(12)),
                    new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = context.Request.IsHttps, MaxAge = TimeSpan.FromHours(12) });
                context.Response.Redirect("/");
                return;
            }
            if (context.Request.Cookies[Cookie] is { Length: > 0 } cookie && Unprotect(protector, cookie) == secret) { await next(); return; }
        }

        if (options.Redirect is { Length: > 0 } redirect && context.Request.Path != redirect)
        {
            context.Response.Redirect(redirect);
            return;
        }

        context.Response.StatusCode = options.Status;
        if (options.Retry is { } retry) context.Response.Headers.RetryAfter = retry.ToString();
        if (options.Refresh is { } refresh) context.Response.Headers["Refresh"] = refresh.ToString();
        if (context.Request.WantsJson())
        {
            await context.Response.WriteAsJsonAsync(new { message = "Service Unavailable" });
            return;
        }
        context.Response.ContentType = "text/html; charset=utf-8";
        if (options.Render is { Length: > 0 } view)
        {
            await context.Response.WriteAsync(await context.RequestServices.GetRequiredService<IViewRenderer>().Render(view, options));
            return;
        }
        await context.Response.WriteAsync(DefaultPage);
    }

    static string? Unprotect(ITimeLimitedDataProtector protector, string value)
    {
        try { return protector.Unprotect(value); }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
    }

    const string DefaultPage = """
        <!DOCTYPE html>
        <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
        <title>Service Unavailable</title>
        <style>body{margin:0;min-height:100vh;display:flex;align-items:center;justify-content:center;font-family:system-ui,sans-serif;color:#374151;background:#f9fafb}
        main{text-align:center;padding:1rem}h1{font-size:1.25rem;font-weight:600}p{color:#6b7280}</style></head>
        <body><main><h1>503 | Service Unavailable</h1><p>We are doing some maintenance. Please check back soon.</p></main></body></html>
        """;
}

internal sealed class DownCommand(MaintenanceStore store) : Command
{
    public override string Signature =>
        "down {--secret= : Bypass path} {--with-secret : Generate a bypass path} {--retry= : Retry-After seconds} " +
        "{--refresh= : Refresh header seconds} {--redirect= : Redirect every request here} {--status=503} {--render= : View to render}";
    public override string Description => "Put the application into maintenance mode";

    public override async Task<int> Handle()
    {
        var secret = Option("secret") is { Length: > 0 } s ? s : Flag("with-secret") ? Str.Random(32) : null;
        static int? Number(string? value) => int.TryParse(value, out var n) ? n : null;
        await store.Write(new MaintenanceOptions
        {
            Secret = secret,
            Retry = Number(Option("retry")),
            Refresh = Number(Option("refresh")),
            Redirect = Option("redirect") is { Length: > 0 } r ? r : null,
            Status = Number(Option("status")) ?? 503,
            Render = Option("render") is { Length: > 0 } v ? v : null,
        });
        Info("Application is now in maintenance mode.");
        if (secret is not null) Info($"Bypass it by visiting /{WebUtility.UrlEncode(secret)}");
        return 0;
    }
}

internal sealed class UpCommand(MaintenanceStore store) : Command
{
    public override string Signature => "up";
    public override string Description => "Bring the application out of maintenance mode";

    public override async Task<int> Handle()
    {
        if (await store.Read() is null) { Info("Application is already up."); return 0; }
        await store.Delete();
        Info("Application is now live.");
        return 0;
    }
}
