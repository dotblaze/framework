namespace DotBlaze;

/// <summary>Request cookies and response cookies, including deferred response cookies.</summary>
public static class Cookie
{
    static CookieJar Jar => Facade.Resolve<CookieJar>();
    public static string? Get(string name, string? fallback = null) => Jar.Context.Request.Cookies[name] ?? fallback;
    public static bool Has(string name) => Jar.Context.Request.Cookies.ContainsKey(name);
    public static void Put(string name, string value, CookieOptions? options = null) => Jar.Put(name, value, options);
    public static void Forget(string name, CookieOptions? options = null) => Jar.Forget(name, options);
    public static void Queue(string name, string value, CookieOptions? options = null) => Jar.Queue(name, value, options);
    public static void QueueForget(string name, CookieOptions? options = null) => Jar.Queue(name, null, options);
}

internal sealed class CookieJar(IHttpContextAccessor accessor)
{
    readonly Dictionary<(string, string?, string?), (string? Value, CookieOptions Options)> queued = [];
    bool registered;
    internal HttpContext Context => accessor.HttpContext ?? throw new InvalidOperationException("Cookies require an HTTP request.");

    CookieOptions Options(CookieOptions? options) => options is null
        ? new() { HttpOnly = true, Secure = Context.Request.IsHttps, SameSite = SameSiteMode.Lax, Path = "/" }
        : new(options);

    public void Put(string name, string value, CookieOptions? options) => Context.Response.Cookies.Append(name, value, Options(options));
    public void Forget(string name, CookieOptions? options) => Context.Response.Cookies.Delete(name, Options(options));

    public void Queue(string name, string? value, CookieOptions? options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (Context.Response.HasStarted) throw new InvalidOperationException("Cookies must be queued before the response starts.");
        var copy = Options(options);
        // Validate when queued, rather than failing later in OnStarting.
        _ = copy.CreateCookieHeader(name, Uri.EscapeDataString(value ?? "")).ToString();
        queued[(name, copy.Path, copy.Domain)] = (value, copy);
        if (registered) return;
        Context.Response.OnStarting(() =>
        {
            foreach (var (key, cookie) in queued)
            {
                if (cookie.Value is null) Context.Response.Cookies.Delete(key.Item1, cookie.Options);
                else Context.Response.Cookies.Append(key.Item1, cookie.Value, cookie.Options);
            }
            queued.Clear();
            return Task.CompletedTask;
        });
        registered = true;
    }
}
