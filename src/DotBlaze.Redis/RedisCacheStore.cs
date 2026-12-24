using Microsoft.Extensions.Configuration;
using StackExchange.Redis;

namespace DotBlaze.Drivers;

internal sealed class RedisCacheConnector(RedisConnections connections) : ICacheConnector
{
    public ICacheStore Connect(string store, IConfigurationSection config, string prefix)
    {
        var name = config["connection"] is { Length: > 0 } connection ? connection : "default";
        return new RedisCacheStore(connections.Multiplexer(name), connections.Database(name), connections.Prefix(name) + prefix);
    }
}

/// <summary>Cache store on Redis: shared by every server, atomic increments and locks.</summary>
internal sealed class RedisCacheStore(ConnectionMultiplexer multiplexer, int database, string prefix) : ICacheStore
{
    IDatabase Db => multiplexer.GetDatabase(database);
    RedisKey Key(string key) => prefix + key;

    const string ReleaseLockScript = """
        if redis.call('get', KEYS[1]) == ARGV[1] then
            return redis.call('del', KEYS[1])
        end
        return 0
        """;

    public async Task<byte[]?> Get(string key) => (byte[]?)await Db.StringGetAsync(Key(key));

    public Task Put(string key, byte[] value, TimeSpan? ttl) => Db.StringSetAsync(Key(key), value, ttl, When.Always);

    public Task<bool> Add(string key, byte[] value, TimeSpan? ttl) => Db.StringSetAsync(Key(key), value, ttl, false, When.NotExists);

    // INCRBY keeps the key's expiry, like Laravel.
    public Task<long> Increment(string key, long by) => Db.StringIncrementAsync(Key(key), by);

    public Task<bool> Forget(string key) => Db.KeyDeleteAsync(Key(key));

    // PERSIST answers false for a key that has no expiry already.
    public async Task<bool> Touch(string key, TimeSpan? ttl) => ttl is { } t
        ? await Db.KeyExpireAsync(Key(key), t)
        : await Db.KeyPersistAsync(Key(key)) || await Db.KeyExistsAsync(Key(key));

    /// <summary>Deletes the keys with this store's prefix (with no prefix: every key in the database, like Laravel).</summary>
    public async Task Flush()
    {
        foreach (var endpoint in multiplexer.GetEndPoints())
        {
            var server = multiplexer.GetServer(endpoint);
            if (server.IsReplica) continue;
            var batch = new List<RedisKey>();
            await foreach (var key in server.KeysAsync(database, prefix + "*", pageSize: 500))
            {
                batch.Add(key);
                if (batch.Count == 500) { await Db.KeyDeleteAsync([.. batch]); batch.Clear(); }
            }
            if (batch.Count > 0) await Db.KeyDeleteAsync([.. batch]);
        }
    }

    public Task<bool> AcquireLock(string name, string owner, TimeSpan ttl) => Db.StringSetAsync(Key("lock:" + name), owner, ttl, false, When.NotExists);

    public async Task<bool> ReleaseLock(string name, string owner) =>
        (int)await Db.ScriptEvaluateAsync(ReleaseLockScript, [Key("lock:" + name)], [owner]) == 1;
}
