using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;

namespace DotBlaze;

/// <summary>
/// URL generation that also works outside a request (queued mail, notifications), and signed URLs
/// (Laravel's <c>URL::signedRoute</c>). Named <c>URL</c> like Laravel's facade, so it does not clash with <c>Controller.Url</c>.
/// </summary>
public static class URL
{
    static UrlGenerator Generator => Facade.Resolve<UrlGenerator>();

    /// <summary>
    /// URL of a named route. Values that are not route parameters become the query string.
    /// Absolute URLs use the current request's host, or the <c>app.url</c> config outside a request.
    /// </summary>
    public static string Route(string name, object? values = null, bool absolute = true) => Generator.Route(name, values, absolute);

    /// <summary>Absolute URL for a path, e.g. <c>URL.To("/posts")</c>.</summary>
    public static string To(string path) => Generator.Absolute(path);

    /// <summary>Force the scheme of generated absolute URLs, like Laravel. Null or empty restores the request / app.url scheme. Configure during provider Boot.</summary>
    public static void ForceScheme(string? scheme) => Generator.ForceScheme(scheme);

    /// <summary>Route URL with a <c>signature</c> query parameter; any change to the path or query makes it invalid.</summary>
    public static string SignedRoute(string name, object? values = null, TimeSpan? expires = null, bool absolute = true) =>
        Generator.Signed(name, values, expires, absolute);

    /// <summary>Signed route URL that also expires after <paramref name="expires"/>.</summary>
    public static string TemporarySignedRoute(string name, TimeSpan expires, object? values = null, bool absolute = true) =>
        Generator.Signed(name, values, expires, absolute);

    /// <summary>True if the request URL carries a valid, unexpired signature.</summary>
    public static bool HasValidSignature(HttpRequest request) => Generator.HasValidSignature(request);
}

internal sealed partial class UrlGenerator(RouteRegistry routes, IHttpContextAccessor accessor, IConfiguration config, IDataProtectionProvider protection)
{
    readonly IDataProtector signer = protection.CreateProtector("DotBlaze.SignedUrl");
    string? forcedScheme;

    public void ForceScheme(string? scheme)
    {
        if (!string.IsNullOrEmpty(scheme) && !Uri.CheckSchemeName(scheme))
            throw new ArgumentException("Use a URL scheme without ://, e.g. https.", nameof(scheme));
        forcedScheme = string.IsNullOrEmpty(scheme) ? null : scheme;
    }

    public string Route(string name, object? values, bool absolute)
    {
        var path = Path(name, values);
        return absolute ? Absolute(path) : path;
    }

    /// <summary>Fills the route pattern; leftover values go to the query string (in the order given).</summary>
    public string Path(string name, object? values)
    {
        var route = routes.All.FirstOrDefault(r => r.RouteName == name)
            ?? throw new InvalidOperationException($"Route '{name}' is not defined.");
        var remaining = Naming.ToDictionary(values)
            .Where(kv => kv.Value is not null)
            .ToDictionary(kv => kv.Key, kv => route.Bindings.TryGetValue(kv.Key, out var binding)
                ? binding.Format(kv.Value!) : Format(kv.Value), StringComparer.OrdinalIgnoreCase);

        var path = Parameter().Replace(route.Pattern, m =>
        {
            var key = m.Groups["name"].Value;
            if (remaining.Remove(key, out var value)) return m.Groups["all"].Success ? value : Uri.EscapeDataString(value);
            if (m.Groups["optional"].Success) return "";
            throw new InvalidOperationException($"Route '{name}' is missing the '{key}' parameter.");
        });
        path = "/" + string.Join('/', path.Split('/', StringSplitOptions.RemoveEmptyEntries));

        return remaining.Count == 0 ? path
            : path + "?" + string.Join("&", remaining.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
    }

    public string Absolute(string path)
    {
        if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https") return path;
        return BaseUrl() + "/" + path.TrimStart('/');
    }

    string BaseUrl()
    {
        if (accessor.HttpContext?.Request is { Host.HasValue: true } request)
            return $"{forcedScheme ?? request.Scheme}://{request.Host}{request.PathBase}".TrimEnd('/');
        var url = config["app:url"];
        if (string.IsNullOrEmpty(url))
            throw new InvalidOperationException("Set the app.url config (e.g. url = Env(\"APP_URL\") in config/App.cs) to build absolute URLs outside a request.");
        var separator = url.IndexOf("://", StringComparison.Ordinal);
        if (forcedScheme is { } scheme && separator >= 0) url = scheme + url[separator..];
        return url.TrimEnd('/');
    }

    // The signature covers the path and query (not the host), so links built by a queue worker with app.url
    // stay valid behind a proxy or on another host name.
    public string Signed(string name, object? values, TimeSpan? expires, bool absolute)
    {
        var all = Naming.ToDictionary(values);
        if (all.Keys.Any(k => k.Equals("signature", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("'signature' is a reserved parameter for signed routes.", nameof(values));
        if (expires is { } ttl) all["expires"] = Date.UtcNow.Add(ttl).ToUnixTimeSeconds();

        var path = Path(name, all);
        var signed = path + (path.Contains('?') ? "&" : "?") + "signature=" + signer.Protect(Digest(Canonical(path)));
        return absolute ? Absolute(signed) : signed;
    }

    public bool HasValidSignature(HttpRequest request)
    {
        var parts = (request.QueryString.Value ?? "").TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).ToList();
        var signature = parts.FirstOrDefault(p => p.StartsWith("signature=", StringComparison.Ordinal));
        if (signature is null) return false;
        parts.Remove(signature);

        var path = request.PathBase.Add(request.Path).Value ?? "/";
        var unsigned = parts.Count == 0 ? path : path + "?" + string.Join("&", parts);
        try
        {
            var expected = signer.Unprotect(Uri.UnescapeDataString(signature["signature=".Length..]));
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(Digest(unsigned))))
                return false;
        }
        catch (CryptographicException) { return false; }
        catch (FormatException) { return false; }

        return request.Query["expires"].ToString() is not { Length: > 0 } expires
            || long.TryParse(expires, out var at) && Date.UtcNow.ToUnixTimeSeconds() <= at;
    }

    // The path is compared decoded (the server decodes it; clients may escape it differently), the query as sent.
    static string Canonical(string pathAndQuery)
    {
        var q = pathAndQuery.IndexOf('?');
        return q < 0 ? Uri.UnescapeDataString(pathAndQuery) : Uri.UnescapeDataString(pathAndQuery[..q]) + pathAndQuery[q..];
    }

    static string Digest(string pathAndQuery) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(pathAndQuery)));

    static string Format(object? value) => value switch
    {
        bool b => b ? "1" : "0",
        IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        _ => value?.ToString() ?? "",
    };

    // {name}, {name?}, {name:int}, {*name}, {**name}
    [GeneratedRegex(@"\{(?<all>\*{1,2})?(?<name>\w+)(:[^}?=]*)?(=[^}?]*)?(?<optional>\?)?\}")]
    private static partial Regex Parameter();
}

/// <summary>Middleware "signed": the URL must carry a valid, unexpired signature (see <see cref="URL.SignedRoute"/>), otherwise 403.</summary>
public sealed class ValidateSignature : IRouteMiddleware
{
    public Task Handle(HttpContext context, Func<Task> next)
    {
        if (URL.HasValidSignature(context.Request)) return next();
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return context.Response.WriteAsync("403 | Invalid signature.");
    }
}
