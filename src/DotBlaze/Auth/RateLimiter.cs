using System.Text;

namespace DotBlaze;

/// <summary>
/// Laravel's RateLimiter: count attempts per key (e.g. "login:email|ip") within a decay window.
/// Unlike ASP.NET Core's rate limiting middleware, only the attempts you <see cref="Hit"/> are counted, so a login
/// form can count failures only and <see cref="Clear"/> them on success.
/// Counts live in the cache store named by cache.limiter (default: the default store), so with redis every server shares them.
/// </summary>
public static class RateLimiter
{
    static RateLimiterStore Store => Facade.Resolve<RateLimiterStore>();

    public static async Task<bool> TooManyAttempts(string key, int maxAttempts) => await Attempts(key) >= maxAttempts;

    /// <summary>Count one attempt; the window starts at the first hit. Returns the number of attempts.</summary>
    public static Task<int> Hit(string key, int decaySeconds = 60) => Store.Hit(key, decaySeconds);

    public static async Task<int> Attempts(string key) => (await Store.Get(key))?.Count ?? 0;

    public static async Task<int> RemainingAttempts(string key, int maxAttempts) => Math.Max(0, maxAttempts - await Attempts(key));

    /// <summary>Seconds until the window resets (0 if there are no attempts).</summary>
    public static async Task<int> AvailableIn(string key) =>
        await Store.Get(key) is { } e ? (int)Math.Max(0, Math.Ceiling((e.ResetAt - DateTimeOffset.UtcNow).TotalSeconds)) : 0;

    public static Task Clear(string key) => Store.Clear(key);

    /// <summary>
    /// Define a named limiter for the <c>throttle:name</c> middleware, like Laravel's <c>RateLimiter::for</c>:
    /// <c>RateLimiter.For("uploads", request => Limit.PerMinute(10).By(Auth.Id()))</c>. The <c>api</c> limiter
    /// (60 per minute per user or IP address) is defined by default.
    /// </summary>
    public static void For(string name, Func<HttpContext, Limit> callback) => Store.Limiters[name] = callback;

    /// <summary>The named limiter, or null.</summary>
    public static Func<HttpContext, Limit>? Limiter(string name) => Store.Limiters.GetValueOrDefault(name);

    /// <summary>Run <paramref name="callback"/> unless the limit is reached (then return false); counts the attempt.</summary>
    public static async Task<bool> Attempt(string key, int maxAttempts, Func<Task> callback, int decaySeconds = 60)
    {
        if (await TooManyAttempts(key, maxAttempts)) return false;
        await Hit(key, decaySeconds);
        await callback();
        return true;
    }
}

internal sealed class RateLimiterStore(IConfiguration config)
{
    internal sealed record Entry(int Count, DateTimeOffset ResetAt);

    public System.Collections.Concurrent.ConcurrentDictionary<string, Func<HttpContext, Limit>> Limiters { get; } = new()
    {
        ["api"] = _ => Limit.PerMinute(60),
    };

    // Through the facade, so Cache.Fake() applies too.
    ICacheStore Store => Facade.Resolve<CacheManager>().Store(config["cache:limiter"] is { Length: > 0 } name ? name : null).Raw;

    static string Key(string key) => "ratelimit:" + key;

    public async Task<Entry?> Get(string key)
    {
        var store = Store;
        if (await store.Get(Key(key) + ":timer") is not { } timer || await store.Get(Key(key)) is not { } hits) return null;
        var resetAt = DateTimeOffset.FromUnixTimeSeconds(long.Parse(Encoding.UTF8.GetString(timer)));
        return resetAt > DateTimeOffset.UtcNow ? new Entry(int.Parse(Encoding.UTF8.GetString(hits)), resetAt) : null;
    }

    // Like Laravel: the timer and the counter are created with the window's expiry, then the counter is incremented atomically.
    public async Task<int> Hit(string key, int decaySeconds)
    {
        var store = Store;
        var decay = TimeSpan.FromSeconds(decaySeconds);
        var resetAt = DateTimeOffset.UtcNow.Add(decay).ToUnixTimeSeconds();
        await store.Add(Key(key) + ":timer", Encoding.UTF8.GetBytes(resetAt.ToString(System.Globalization.CultureInfo.InvariantCulture)), decay);
        var added = await store.Add(Key(key), "0"u8.ToArray(), decay);
        var hits = await store.Increment(Key(key), 1);
        if (!added && hits == 1) await store.Put(Key(key), "1"u8.ToArray(), decay);   // the counter expired between the two calls
        return (int)hits;
    }

    public async Task Clear(string key)
    {
        await Store.Forget(Key(key));
        await Store.Forget(Key(key) + ":timer");
    }
}
