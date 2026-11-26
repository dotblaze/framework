using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;

namespace DotBlaze;

/// <summary>
/// Laravel's RateLimiter: count attempts per key (e.g. "login:email|ip") within a decay window.
/// Unlike ASP.NET Core's rate limiting middleware, only the attempts you <see cref="Hit"/> are counted, so a login
/// form can count failures only and <see cref="Clear"/> them on success.
/// Stored in <see cref="IDistributedCache"/> (in memory by default, so per server until a shared cache is configured).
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

    /// <summary>Run <paramref name="callback"/> unless the limit is reached (then return false); counts the attempt.</summary>
    public static async Task<bool> Attempt(string key, int maxAttempts, Func<Task> callback, int decaySeconds = 60)
    {
        if (await TooManyAttempts(key, maxAttempts)) return false;
        await Hit(key, decaySeconds);
        await callback();
        return true;
    }
}

internal sealed class RateLimiterStore(IDistributedCache cache)
{
    internal sealed record Entry(int Count, DateTimeOffset ResetAt);

    static string CacheKey(string key) => "dotblaze:ratelimit:" + key;

    public async Task<Entry?> Get(string key)
    {
        var bytes = await cache.GetAsync(CacheKey(key));
        if (bytes is null) return null;
        var entry = JsonSerializer.Deserialize<Entry>(bytes);
        return entry is not null && entry.ResetAt > DateTimeOffset.UtcNow ? entry : null;
    }

    // shortcut: read-then-write is not atomic across concurrent requests; a few extra attempts can slip through under load.
    public async Task<int> Hit(string key, int decaySeconds)
    {
        var current = await Get(key);
        var entry = current is null ? new Entry(1, DateTimeOffset.UtcNow.AddSeconds(decaySeconds)) : current with { Count = current.Count + 1 };
        await cache.SetAsync(CacheKey(key), JsonSerializer.SerializeToUtf8Bytes(entry),
            new DistributedCacheEntryOptions { AbsoluteExpiration = entry.ResetAt });
        return entry.Count;
    }

    public Task Clear(string key) => cache.RemoveAsync(CacheKey(key));
}
