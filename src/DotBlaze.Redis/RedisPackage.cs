using System.Collections.Concurrent;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using StackExchange.Redis.KeyspaceIsolation;

namespace DotBlaze.Drivers;

/// <summary>Loaded by DotBlaze when a setting uses the redis driver (queue, cache, session, app.keys_driver, broadcasting.driver).</summary>
public sealed class RedisPackage : IDotBlazePackage
{
    public void Register(IServiceCollection services, IConfiguration config)
    {
        var connections = new RedisConnections(config);
        services.AddSingleton(connections);
        services.AddKeyedSingleton<IQueueConnector, RedisQueueConnector>("redis");
        services.AddKeyedSingleton<ICacheConnector, RedisCacheConnector>("redis");

        // Data Protection keys shared by every server (auth cookies, CSRF, Crypt, signed URLs, live snapshots).
        if (config["app:keys_driver"] == "redis")
        {
            var name = config["app:keys_connection"] ?? "default";
            services.AddDataProtection().PersistKeysToStackExchangeRedis(
                () => connections.Multiplexer(name).GetDatabase(connections.Database(name)),
                connections.Prefix(name) + "dotblaze:data-protection-keys");
        }

        // SignalR backplane: broadcast notifications reach browsers connected to any server, also from queue:work.
        if (config["broadcasting:driver"] == "redis")
        {
            var name = config["broadcasting:connection"] ?? "default";
            // The connection's prefix also prefixes its pub/sub channels (set on the multiplexer), so apps sharing a Redis stay apart.
            services.AddSignalR().AddStackExchangeRedis(o =>
                o.ConnectionFactory = _ => Task.FromResult<IConnectionMultiplexer>(connections.Multiplexer(name)));
            services.AddSingleton<BroadcastBackplane>();
        }
    }
}

/// <summary>
/// Redis connections from config/Database.cs: <c>redis = new { @default = new { host, port, password, database, prefix } }</c>
/// (or "url": "host:port,password=..."). One multiplexer per connection, shared by the whole process.
/// </summary>
public sealed class RedisConnections(IConfiguration config)
{
    readonly ConcurrentDictionary<string, Lazy<ConnectionMultiplexer>> multiplexers = new();

    IConfigurationSection Section(string name)
    {
        var section = config.GetSection($"database:redis:{name}");
        if (!section.Exists())
            throw new InvalidOperationException($"Redis connection '{name}' is not defined in config/Database.cs (redis = new {{ {name} = new {{ ... }} }}).");
        return section;
    }

    public ConnectionMultiplexer Multiplexer(string name) =>
        multiplexers.GetOrAdd(name, n => new Lazy<ConnectionMultiplexer>(() => ConnectionMultiplexer.Connect(Options(n)))).Value;

    public int Database(string name) => Section(name).GetValue("database", 0);

    /// <summary>Prefix for every key of this connection (e.g. to share one Redis between apps).</summary>
    public string Prefix(string name) => Section(name)["prefix"] ?? "";

    /// <summary>The connection's database, with its key prefix applied.</summary>
    public IDatabase Connection(string name = "default")
    {
        var db = Multiplexer(name).GetDatabase(Database(name));
        return Prefix(name) is { Length: > 0 } prefix ? db.WithKeyPrefix(prefix) : db;
    }

    ConfigurationOptions Options(string name)
    {
        var section = Section(name);
        var options = section["url"] is { Length: > 0 } url ? ConfigurationOptions.Parse(url) : new ConfigurationOptions();
        if (section["url"] is not { Length: > 0 })
            options.EndPoints.Add(section["host"] is { Length: > 0 } host ? host : "127.0.0.1", section.GetValue("port", 6379));
        if (section["username"] is { Length: > 0 } user) options.User = user;
        if (section["password"] is { Length: > 0 } password) options.Password = password;
        if (section.GetValue("tls", false)) options.Ssl = true;
        options.AbortOnConnectFail = false;
        if (section["prefix"] is { Length: > 0 } prefix) options.ChannelPrefix = RedisChannel.Literal(prefix);
        options.ClientName = config["app:name"] ?? "DotBlaze";
        return options;
    }
}
