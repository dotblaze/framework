using System.Collections.Concurrent;
using System.Text.Json;

namespace DotBlaze;

/// <summary>
/// A cache store: raw values with an optional expiry, atomic counters, and locks.
/// Built in: "memory" (per process) and "database". The "redis" store comes from DotBlaze.Redis.
/// </summary>
public interface ICacheStore
{
    Task<byte[]?> Get(string key);
    /// <summary>Store a value; <paramref name="ttl"/> null = forever.</summary>
    Task Put(string key, byte[] value, TimeSpan? ttl);
    /// <summary>Store only if the key does not exist (atomic). True if stored.</summary>
    Task<bool> Add(string key, byte[] value, TimeSpan? ttl);
    /// <summary>Add to an integer value (a missing key counts as 0) atomically; the expiry is kept. Returns the new value.</summary>
    Task<long> Increment(string key, long by);
    Task<bool> Forget(string key);
    /// <summary>Give an existing key a new expiry (null = forever). False if it does not exist.</summary>
    async Task<bool> Touch(string key, TimeSpan? ttl)
    {
        if (await Get(key) is not { } value) return false;
        await Put(key, value, ttl);
        return true;
    }
    /// <summary>Remove every key of this store (its prefix).</summary>
    Task Flush();
    /// <summary>Take a lock for <paramref name="owner"/> if nobody holds it (atomic).</summary>
    Task<bool> AcquireLock(string name, string owner, TimeSpan ttl);
    /// <summary>Release the lock only if <paramref name="owner"/> holds it.</summary>
    Task<bool> ReleaseLock(string name, string owner);
}

/// <summary>Creates a cache store from its config section; register with <c>services.AddKeyedSingleton&lt;ICacheConnector, T&gt;("driver")</c>.</summary>
public interface ICacheConnector
{
    ICacheStore Connect(string store, IConfigurationSection config, string prefix);
}

/// <summary>
/// Laravel's Cache facade: <c>await Cache.Remember("posts.count", TimeSpan.FromMinutes(5), () => Post.Query().Count())</c>.
/// Stores are configured in config/Cache.cs; values are stored as JSON.
/// </summary>
public static class Cache
{
    static CacheManager Manager => Facade.Resolve<CacheManager>();

    /// <summary>Another store from config/Cache.cs, e.g. <c>Cache.Store("redis")</c>.</summary>
    public static CacheRepository Store(string? name = null) => Manager.Store(name);

    public static Task<T?> Get<T>(string key, T? fallback = default) => Store().Get(key, fallback);
    public static Task<bool> Has(string key) => Store().Has(key);
    public static Task<bool> Missing(string key) => Store().Missing(key);
    public static Task Put<T>(string key, T value, TimeSpan? ttl = null) => Store().Put(key, value, ttl);
    public static Task Forever<T>(string key, T value) => Store().Forever(key, value);
    public static Task<bool> Add<T>(string key, T value, TimeSpan? ttl = null) => Store().Add(key, value, ttl);
    public static Task<T> Remember<T>(string key, TimeSpan ttl, Func<Task<T>> value) => Store().Remember(key, ttl, value);
    public static Task<T> RememberForever<T>(string key, Func<Task<T>> value) => Store().RememberForever(key, value);
    public static Task<T?> Pull<T>(string key, T? fallback = default) => Store().Pull(key, fallback);
    public static Task<long> Increment(string key, long by = 1) => Store().Increment(key, by);
    public static Task<long> Decrement(string key, long by = 1) => Store().Decrement(key, by);
    public static Task<bool> Forget(string key) => Store().Forget(key);
    /// <summary>Let an existing item live for <paramref name="ttl"/> from now (null = forever), without reading it. False if there is none.</summary>
    public static Task<bool> Touch(string key, TimeSpan? ttl = null) => Store().Touch(key, ttl);
    public static Task Flush() => Store().Flush();
    /// <summary>Items that can be removed together: <c>Cache.Tags("posts", "users").Put(...)</c>, then <c>Cache.Tags("posts").Flush()</c>.</summary>
    public static TaggedCache Tags(params string[] tags) => Store().Tags(tags);
    /// <summary>An atomic lock, e.g. to run something on only one server at a time.</summary>
    public static CacheLock Lock(string name, TimeSpan ttl, string? owner = null) => Store().Lock(name, ttl, owner);

    /// <summary>Use a fresh in-memory cache for this test flow (every store name maps to it).</summary>
    public static CacheRepository Fake()
    {
        var manager = new CacheManager(new MemoryCacheStore());
        Facade.Swap(manager);
        return manager.Store();
    }
}

/// <summary>Typed access to one cache store.</summary>
public sealed class CacheRepository(ICacheStore store, string name = "default")
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public ICacheStore Raw => store;

    /// <summary>The store's name in config/Cache.cs.</summary>
    public string Name => name;

    // Reads and writes emit CacheHit / CacheMissed / CacheKeyWritten / CacheKeyForgotten for monitoring.
    async Task<byte[]?> Read(string key)
    {
        var bytes = await store.Get(key);
        if (bytes is null) Instrumentation.Emit(() => new CacheMissed(key, name));
        else Instrumentation.Emit(() => new CacheHit(key, name));
        return bytes;
    }

    async Task Write(string key, byte[] value, TimeSpan? ttl)
    {
        await store.Put(key, value, ttl);
        Instrumentation.Emit(() => new CacheKeyWritten(key, name, ttl));
    }

    public async Task<T?> Get<T>(string key, T? fallback = default) =>
        await Read(key) is { } bytes ? JsonSerializer.Deserialize<T>(bytes, Json) : fallback;

    public async Task<bool> Has(string key) => await Read(key) is not null;
    public async Task<bool> Missing(string key) => !await Has(key);

    public Task Put<T>(string key, T value, TimeSpan? ttl = null) => Write(key, Encode(value), ttl);
    public Task Forever<T>(string key, T value) => Write(key, Encode(value), null);

    public async Task<bool> Add<T>(string key, T value, TimeSpan? ttl = null)
    {
        var added = await store.Add(key, Encode(value), ttl);
        if (added) Instrumentation.Emit(() => new CacheKeyWritten(key, name, ttl));
        return added;
    }

    /// <summary>The cached value, or compute it, store it for <paramref name="ttl"/>, and return it.</summary>
    public async Task<T> Remember<T>(string key, TimeSpan ttl, Func<Task<T>> value)
    {
        if (await Read(key) is { } bytes) return JsonSerializer.Deserialize<T>(bytes, Json)!;
        var computed = await value();
        await Write(key, Encode(computed), ttl);
        return computed;
    }

    public async Task<T> RememberForever<T>(string key, Func<Task<T>> value)
    {
        if (await Read(key) is { } bytes) return JsonSerializer.Deserialize<T>(bytes, Json)!;
        var computed = await value();
        await Write(key, Encode(computed), null);
        return computed;
    }

    public async Task<T?> Pull<T>(string key, T? fallback = default)
    {
        var value = await Get(key, fallback);
        await Forget(key);
        return value;
    }

    public Task<long> Increment(string key, long by = 1) => store.Increment(key, by);
    public Task<long> Decrement(string key, long by = 1) => store.Increment(key, -by);

    public async Task<bool> Forget(string key)
    {
        var removed = await store.Forget(key);
        Instrumentation.Emit(() => new CacheKeyForgotten(key, name));
        return removed;
    }

    /// <summary>Let an existing item live for <paramref name="ttl"/> from now (null = forever), without reading it. False if there is none.</summary>
    public Task<bool> Touch(string key, TimeSpan? ttl = null) => store.Touch(key, ttl);

    public Task Flush() => store.Flush();
    /// <summary>Items that can be removed together, see <see cref="Cache.Tags"/>.</summary>
    public TaggedCache Tags(params string[] tags) => new(this, tags);
    public CacheLock Lock(string name, TimeSpan ttl, string? owner = null) => new(store, name, ttl, owner ?? Str.Random(16));

    static byte[] Encode<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Json);
}

/// <summary>Laravel's atomic lock. Release it when done (or let it expire after its ttl).</summary>
public sealed class CacheLock(ICacheStore store, string name, TimeSpan ttl, string owner)
{
    /// <summary>Who holds the lock; pass it to <see cref="Cache.Lock"/> in another process to release it there.</summary>
    public string Owner => owner;

    public Task<bool> Get() => store.AcquireLock(name, owner, ttl);

    /// <summary>Run <paramref name="work"/> if the lock is free, then release it. False if someone else holds it.</summary>
    public async Task<bool> Get(Func<Task> work)
    {
        if (!await Get()) return false;
        try { await work(); }
        finally { await Release(); }
        return true;
    }

    /// <summary>Wait up to <paramref name="wait"/> for the lock, then run <paramref name="work"/>; throws <see cref="TimeoutException"/> otherwise.</summary>
    public async Task Block(TimeSpan wait, Func<Task> work)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        while (!await Get())
        {
            if (System.Diagnostics.Stopwatch.GetElapsedTime(started) >= wait) throw new TimeoutException($"Could not acquire the lock '{name}' within {wait.TotalSeconds:0.#} seconds.");
            await Task.Delay(100);
        }
        try { await work(); }
        finally { await Release(); }
    }

    public Task<bool> Release() => store.ReleaseLock(name, owner);
}

/// <summary>Stores from config/Cache.cs: <c>new { @default = "memory", prefix = "...", stores = new { memory = new { driver = "memory" } } }</c>.</summary>
public sealed class CacheManager
{
    readonly IConfiguration? config;
    readonly IServiceProvider? services;
    readonly ICacheStore? only;
    readonly ConcurrentDictionary<string, CacheRepository> stores = new();

    public CacheManager(IConfiguration config, IServiceProvider services)
    {
        this.config = config;
        this.services = services;
    }

    internal CacheManager(ICacheStore only) => this.only = only;

    public string DefaultStore => config?["cache:default"] is { Length: > 0 } name ? name : "memory";

    public CacheRepository Store(string? name = null)
    {
        if (only is not null) return stores.GetOrAdd("", _ => new CacheRepository(only, "fake"));
        return stores.GetOrAdd(name ?? DefaultStore, Create);
    }

    CacheRepository Create(string name)
    {
        var section = config!.GetSection($"cache:stores:{name}");
        var driver = section["driver"] ?? name;
        var prefix = section["prefix"] ?? config["cache:prefix"] ?? "";
        ICacheStore store = driver switch
        {
            "memory" or "array" => new MemoryCacheStore(),
            "database" => new DatabaseCacheStore(section["connection"], section["table"] ?? "cache", section["lock_table"] ?? "cache_locks", prefix),
            "failover" => Failover(name, section),
            _ => services!.GetKeyedService<ICacheConnector>(driver)?.Connect(name, section, prefix)
                 ?? throw new InvalidOperationException(driver == "redis"
                     ? "The redis cache store requires package DotBlaze.Redis. Run: dotnet add package DotBlaze.Redis"
                     : $"Unknown cache driver '{driver}' (options: memory, database, redis, failover)."),
        };
        return new CacheRepository(store, name);
    }

    FailoverCacheStore Failover(string name, IConfigurationSection section)
    {
        var names = section.GetSection("stores").Get<string[]>() ?? [];
        if (names.Length == 0) throw new InvalidOperationException($"Cache store '{name}' uses the failover driver, so it needs a list of stores: stores = new[] {{ \"redis\", \"database\" }}.");
        if (names.FirstOrDefault(n => config![$"cache:stores:{n}:driver"] == "failover" || n == name) is { } nested)
            throw new InvalidOperationException($"Cache store '{name}' cannot fail over to '{nested}', which is a failover store too.");
        // Created when first used: connecting to a store that is down must not stop the others.
        return new(names, n => Store(n).Raw, services!.GetRequiredService<ILogger<FailoverCacheStore>>());
    }
}

/// <summary>In-process cache (driver "memory"). Each server has its own; use redis to share.</summary>
public sealed class MemoryCacheStore : ICacheStore
{
    readonly ConcurrentDictionary<string, (byte[] Value, DateTimeOffset? Expires)> items = new();
    readonly object gate = new();
    DateTimeOffset swept = Date.UtcNow;

    internal int Count => items.Count;

    // Reading an expired key removes it, but some are never read again (items of a flushed tag). Called inside the gate.
    void Sweep()
    {
        var now = Date.UtcNow;
        if (now - swept < TimeSpan.FromMinutes(1)) return;
        swept = now;
        foreach (var (key, item) in items)
            if (item.Expires <= now) items.TryRemove(key, out _);
    }

    bool TryRead(string key, out byte[] value)
    {
        if (items.TryGetValue(key, out var item))
        {
            if (item.Expires is null || item.Expires > Date.UtcNow)
            {
                value = item.Value;
                return true;
            }
            items.TryRemove(key, out _);
        }
        value = [];
        return false;
    }

    static DateTimeOffset? Expiry(TimeSpan? ttl) => ttl is { } t ? Date.UtcNow.Add(t) : null;

    public Task<byte[]?> Get(string key) => Task.FromResult(TryRead(key, out var v) ? v : null);

    public Task Put(string key, byte[] value, TimeSpan? ttl)
    {
        lock (gate)
        {
            Sweep();
            items[key] = (value, Expiry(ttl));
        }
        return Task.CompletedTask;
    }

    public Task<bool> Add(string key, byte[] value, TimeSpan? ttl)
    {
        lock (gate)
        {
            Sweep();
            if (TryRead(key, out _)) return Task.FromResult(false);
            items[key] = (value, Expiry(ttl));
            return Task.FromResult(true);
        }
    }

    public Task<long> Increment(string key, long by)
    {
        lock (gate)
        {
            long current = 0;
            DateTimeOffset? expires = null;
            if (TryRead(key, out var bytes))
            {
                current = long.Parse(System.Text.Encoding.UTF8.GetString(bytes), System.Globalization.CultureInfo.InvariantCulture);
                expires = items[key].Expires;
            }
            var next = current + by;
            items[key] = (System.Text.Encoding.UTF8.GetBytes(next.ToString(System.Globalization.CultureInfo.InvariantCulture)), expires);
            return Task.FromResult(next);
        }
    }

    public Task<bool> Forget(string key) => Task.FromResult(items.TryRemove(key, out _));

    public Task<bool> Touch(string key, TimeSpan? ttl)
    {
        lock (gate)
        {
            if (!TryRead(key, out var value)) return Task.FromResult(false);
            items[key] = (value, Expiry(ttl));
            return Task.FromResult(true);
        }
    }

    public Task Flush()
    {
        items.Clear();
        return Task.CompletedTask;
    }

    public Task<bool> AcquireLock(string name, string owner, TimeSpan ttl) =>
        Add("lock:" + name, System.Text.Encoding.UTF8.GetBytes(owner), ttl);

    public Task<bool> ReleaseLock(string name, string owner)
    {
        lock (gate)
        {
            if (!TryRead("lock:" + name, out var held) || System.Text.Encoding.UTF8.GetString(held) != owner) return Task.FromResult(false);
            items.TryRemove("lock:" + name, out _);
            return Task.FromResult(true);
        }
    }
}
