using System.Security.Cryptography;
using System.Text;

namespace DotBlaze;

/// <summary>
/// Cache items stored under one or more tags (<see cref="Cache.Tags"/>); works with every store. An item is only
/// found through the same set of tags it was stored with, in any order. Flushing one tag removes every item that has it.
/// </summary>
/// <remarks>
/// Each tag has a random ID in the cache, and an item's key contains a hash of its tags' IDs. Flushing replaces the
/// ID, so old items can no longer be found; the store drops them when they expire.
/// </remarks>
public sealed class TaggedCache
{
    readonly CacheRepository cache;
    readonly string[] tags;

    internal TaggedCache(CacheRepository cache, string[] tags)
    {
        if (tags.Length == 0 || tags.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException("Give at least one non-empty tag.", nameof(tags));
        this.cache = cache;
        this.tags = [.. tags.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    public async Task<T?> Get<T>(string key, T? fallback = default) => await (await Items()).Get(key, fallback);
    public async Task<bool> Has(string key) => await (await Items()).Has(key);
    public async Task<bool> Missing(string key) => !await Has(key);
    public async Task Put<T>(string key, T value, TimeSpan? ttl = null) => await (await Items()).Put(key, value, ttl);
    public async Task Forever<T>(string key, T value) => await (await Items()).Forever(key, value);
    public async Task<bool> Add<T>(string key, T value, TimeSpan? ttl = null) => await (await Items()).Add(key, value, ttl);
    /// <summary>The cached value, or compute and store it. If a tag is flushed meanwhile, the computed value is returned but not kept.</summary>
    public async Task<T> Remember<T>(string key, TimeSpan ttl, Func<Task<T>> value) => await (await Items()).Remember(key, ttl, value);
    public async Task<T> RememberForever<T>(string key, Func<Task<T>> value) => await (await Items()).RememberForever(key, value);
    public async Task<T?> Pull<T>(string key, T? fallback = default) => await (await Items()).Pull(key, fallback);
    public async Task<long> Increment(string key, long by = 1) => await (await Items()).Increment(key, by);
    public async Task<long> Decrement(string key, long by = 1) => await (await Items()).Decrement(key, by);
    public async Task<bool> Touch(string key, TimeSpan? ttl = null) => await (await Items()).Touch(key, ttl);
    public async Task<bool> Forget(string key) => await (await Items()).Forget(key);

    /// <summary>Remove every item that has at least one of these tags.</summary>
    public async Task Flush()
    {
        foreach (var tag in tags) await cache.Raw.Put(TagKey(tag), NewId(), null);
    }

    static string TagKey(string tag) => $"tag:{tag}:id";
    static byte[] NewId() => Encoding.UTF8.GetBytes(Guid.NewGuid().ToString("N"));

    // Resolved once per operation: a value computed while a tag is flushed is written under the old, unreachable key.
    async Task<CacheRepository> Items()
    {
        var ids = new StringBuilder();
        foreach (var tag in tags) ids.Append(Encoding.UTF8.GetString(await Id(tag))).Append('|');
        var prefix = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ids.ToString())))[..32] + ":";
        return new CacheRepository(new PrefixedStore(cache.Raw, prefix), cache.Name);
    }

    async Task<byte[]> Id(string tag)
    {
        var key = TagKey(tag);
        // Add is atomic, so when two processes create the ID together both end up with the same one.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (await cache.Raw.Get(key) is { } id) return id;
            var created = NewId();
            if (await cache.Raw.Add(key, created, null)) return created;
        }
        throw new InvalidOperationException($"Could not create the cache tag '{tag}'.");
    }

    sealed class PrefixedStore(ICacheStore store, string prefix) : ICacheStore
    {
        public Task<byte[]?> Get(string key) => store.Get(prefix + key);
        public Task Put(string key, byte[] value, TimeSpan? ttl) => store.Put(prefix + key, value, ttl);
        public Task<bool> Add(string key, byte[] value, TimeSpan? ttl) => store.Add(prefix + key, value, ttl);
        public Task<long> Increment(string key, long by) => store.Increment(prefix + key, by);
        public Task<bool> Forget(string key) => store.Forget(prefix + key);
        public Task<bool> Touch(string key, TimeSpan? ttl) => store.Touch(prefix + key, ttl);
        // Not reachable through TaggedCache, which flushes by tag and has no locks.
        public Task Flush() => throw new NotSupportedException();
        public Task<bool> AcquireLock(string name, string owner, TimeSpan ttl) => throw new NotSupportedException();
        public Task<bool> ReleaseLock(string name, string owner) => throw new NotSupportedException();
    }
}
