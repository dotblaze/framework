using System.Collections.Concurrent;
using System.Diagnostics;

namespace DotBlaze;

/// <summary>Dispatched when a store of a "failover" cache fails and the next one is used. Once per outage, not for every call.</summary>
public sealed record CacheFailedOver(string Store, Exception Exception);

/// <summary>
/// Driver "failover": uses the first store that works. After a failure a store is left alone for a few seconds, so that
/// requests do not all wait for a server that is down.
/// </summary>
internal sealed class FailoverCacheStore(string[] names, Func<string, ICacheStore> store, ILogger log) : ICacheStore
{
    static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(5);
    readonly ConcurrentDictionary<string, long> failedAt = new();

    bool Resting(string name) => failedAt.TryGetValue(name, out var at) && Stopwatch.GetElapsedTime(at) < Cooldown;

    async Task<TResult> Try<TResult>(Func<ICacheStore, Task<TResult>> work)
    {
        // Stores that are resting come last: they are still better than nothing when every other store fails too.
        var order = names.Where(n => !Resting(n)).Concat(names.Where(Resting)).ToList();
        for (var i = 0; ; i++)
        {
            try
            {
                var result = await work(store(order[i]));
                failedAt.TryRemove(order[i], out _);
                return result;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                await Failed(order[i], e);
                if (i == order.Count - 1) throw;
            }
        }
    }

    async Task Failed(string name, Exception e)
    {
        var known = failedAt.ContainsKey(name);
        failedAt[name] = Stopwatch.GetTimestamp();
        if (known) return;
        log.LogError(e, "Cache store [{Store}] failed; using the next one", name);
        try { if (ServiceScope.TryCurrent is not null) await Event.Dispatch(new CacheFailedOver(name, e)); }
        catch (Exception listener) { log.LogError(listener, "A CacheFailedOver listener threw an exception"); }
    }

    async Task Try(Func<ICacheStore, Task> work) => await Try(async s => { await work(s); return true; });

    public Task<byte[]?> Get(string key) => Try(s => s.Get(key));
    public Task Put(string key, byte[] value, TimeSpan? ttl) => Try(s => s.Put(key, value, ttl));
    public Task<bool> Add(string key, byte[] value, TimeSpan? ttl) => Try(s => s.Add(key, value, ttl));
    public Task<long> Increment(string key, long by) => Try(s => s.Increment(key, by));
    public Task<bool> Forget(string key) => Try(s => s.Forget(key));
    public Task<bool> Touch(string key, TimeSpan? ttl) => Try(s => s.Touch(key, ttl));
    public Task<bool> AcquireLock(string name, string owner, TimeSpan ttl) => Try(s => s.AcquireLock(name, owner, ttl));

    public async Task Flush()
    {
        Exception? error = null;
        var flushed = false;
        foreach (var name in names)
        {
            try { await store(name).Flush(); flushed = true; }
            catch (Exception e) when (e is not OperationCanceledException) { error = e; await Failed(name, e); }
        }
        if (!flushed) throw error!;
    }

    // The lock can be in another store than the one that works now.
    public async Task<bool> ReleaseLock(string name, string owner)
    {
        foreach (var candidate in names.OrderBy(Resting))
        {
            try { if (await store(candidate).ReleaseLock(name, owner)) return true; }
            catch (Exception e) when (e is not OperationCanceledException) { await Failed(candidate, e); }
        }
        return false;
    }
}
