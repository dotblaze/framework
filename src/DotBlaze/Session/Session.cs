using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace DotBlaze;

/// <summary>
/// Laravel's session: data kept per visitor between requests, identified by a cookie.
/// <code>
/// await Session.Put("cart.count", 3);
/// var count = await Session.Get&lt;int&gt;("cart.count");
/// </code>
/// The data is stored in a <see cref="Cache"/> store (<c>session.store</c> in <c>config/session.json</c>, default: the default
/// cache store), so with <c>redis</c> every server shares it. It is loaded on first use and saved before the response is sent;
/// a request that never touches the session costs nothing. Flash data for the next request stays in <c>.With(...)</c> (TempData).
/// </summary>
public static class Session
{
    static SessionManager Manager => Facade.Resolve<SessionManager>();

    public static async Task<T?> Get<T>(string key, T? fallback = default) => await Manager.Get(key, fallback);
    public static async Task<bool> Has(string key) => (await Manager.Data()).ContainsKey(key);
    public static async Task Put<T>(string key, T value) => await Manager.Set(key, JsonSerializer.SerializeToElement(value, JsonSerializerOptions.Web));
    public static async Task Forget(params string[] keys) => await Manager.Remove(keys);

    /// <summary>Read a value and remove it.</summary>
    public static async Task<T?> Pull<T>(string key, T? fallback = default)
    {
        var value = await Get(key, fallback);
        await Forget(key);
        return value;
    }

    public static async Task<long> Increment(string key, long by = 1)
    {
        var value = await Get<long>(key) + by;
        await Put(key, value);
        return value;
    }

    public static Task<long> Decrement(string key, long by = 1) => Increment(key, -by);

    /// <summary>Add a value to an array in the session: <c>Session.Push("recent.posts", post.Id)</c>.</summary>
    public static async Task Push<T>(string key, T value)
    {
        var list = await Get<List<T>>(key) ?? [];
        list.Add(value);
        await Put(key, list);
    }

    /// <summary>Every value, as JSON.</summary>
    public static async Task<IReadOnlyDictionary<string, JsonElement>> All() => await Manager.Data();

    /// <summary>Remove every value (the session id stays).</summary>
    public static Task Flush() => Manager.Flush();

    /// <summary>A new session id with the same data (DotBlaze does this on login, against session fixation).</summary>
    public static Task Regenerate() => Manager.Regenerate();

    /// <summary>Remove every value and start a new session id (DotBlaze does this on logout).</summary>
    public static Task Invalidate() => Manager.Invalidate();

    /// <summary>The session id (created on first use).</summary>
    public static async Task<string> Id() => await Manager.EnsureId();
}

/// <summary>The session of the current request. Scoped.</summary>
internal sealed class SessionManager(IHttpContextAccessor accessor, IConfiguration config, IDataProtectionProvider protection)
{
    readonly IDataProtector protector = protection.CreateProtector("DotBlaze.Session");
    Dictionary<string, JsonElement>? data;
    string? id;
    bool dirty, started, loaded, cookieRegistered, saved;

    string CookieName => config["session:cookie"] ?? ".dotblaze.session";
    TimeSpan Lifetime => TimeSpan.FromMinutes(config.GetValue("session:lifetime", 120));
    CacheRepository Store => Cache.Store(config["session:store"] is { Length: > 0 } store ? store : null);
    static string Key(string id) => "session:" + id;

    HttpContext Context => accessor.HttpContext ?? throw new InvalidOperationException("The session is only available during an HTTP request.");

    /// <summary>A session was used in this request, or the visitor already has one.</summary>
    public bool Exists => started || Context.Request.Cookies.ContainsKey(CookieName);

    public async Task<Dictionary<string, JsonElement>> Data()
    {
        if (loaded) return data!;
        loaded = true;
        if (Context.Request.Cookies[CookieName] is { Length: > 0 } cookie && Unprotect(cookie) is { } existing
            && await Store.Get<Dictionary<string, JsonElement>>(Key(existing)) is { } stored)
        {
            id = existing;
            data = stored;
            Start();
        }
        else data = [];
        return data;
    }

    public async Task<T?> Get<T>(string key, T? fallback)
    {
        var values = await Data();
        return values.TryGetValue(key, out var value) ? value.Deserialize<T>(JsonSerializerOptions.Web) : fallback;
    }

    public async Task Set(string key, JsonElement value)
    {
        (await Data())[key] = value;
        Changed();
    }

    public async Task Remove(string[] keys)
    {
        var values = await Data();
        foreach (var key in keys) values.Remove(key);
        Changed();
    }

    public async Task Flush()
    {
        (await Data()).Clear();
        Changed();
    }

    public async Task<string> EnsureId()
    {
        await Data();
        if (id is null) Changed();
        return id!;
    }

    public async Task Regenerate()
    {
        if (!Exists) return;
        var values = await Data();
        if (id is not null) await Store.Forget(Key(id));
        id = null;
        data = values;
        Changed();
    }

    public async Task Invalidate()
    {
        if (!Exists) return;
        await Data();
        if (id is not null) await Store.Forget(Key(id));
        id = null;
        data = [];
        Changed();
    }

    void Changed()
    {
        dirty = true;
        id ??= Str.Random(40);
        Start();
    }

    void Start()
    {
        started = true;
        if (cookieRegistered) return;
        cookieRegistered = true;
        var context = Context;
        context.Response.OnStarting(async () =>
        {
            await ServiceScope.Use(context.RequestServices, Save);
            // Sliding expiry: the cookie and the stored data last for the lifetime after the last request.
            context.Response.Cookies.Append(CookieName, protector.Protect(id!), new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = context.Request.IsHttps,
                IsEssential = true,
                Expires = DateTimeOffset.UtcNow.Add(Lifetime),
            });
        });
    }

    /// <summary>Store the data (before the response starts, and again at the end if it changed after that).</summary>
    public async Task Save()
    {
        if (!started || id is null || (saved && !dirty)) return;
        await Store.Put(Key(id), data ?? [], Lifetime);   // the first save also renews the lifetime
        (dirty, saved) = (false, true);
    }

    string? Unprotect(string cookie)
    {
        try { return protector.Unprotect(cookie); }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
    }
}
