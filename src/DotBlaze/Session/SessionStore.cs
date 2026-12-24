using System.Text;
using System.Text.Json;

namespace DotBlaze;

/// <summary>Server-side sessions, isolated from application cache stores.</summary>
internal sealed class SessionStore(IConfiguration config, IServiceProvider services)
{
    public string Driver { get; } = config["session:driver"] ?? "memory";
    readonly Lazy<ICacheStore> cache = new(() => (config["session:driver"] ?? "memory") switch
    {
        "memory" => new MemoryCacheStore(),
        "redis" => services.GetKeyedService<ICacheConnector>("redis")?.Connect("session", config.GetSection("session"), config["session:prefix"] ?? "session:")
            ?? throw new InvalidOperationException("The redis session driver requires package DotBlaze.Redis. Run: dotnet add package DotBlaze.Redis"),
        var driver => throw new InvalidOperationException($"Unknown session driver '{driver}' (options: memory, redis, database, cookie)."),
    });

    TableQuery Table() => DB.Connection(config["session:connection"] is { Length: > 0 } connection ? connection : null).OnWriteConnection()
        .Table(config["session:table"] ?? "sessions");
    public TimeSpan Lifetime => TimeSpan.FromMinutes(config.GetValue("session:lifetime", 120));

    public async Task<Dictionary<string, JsonElement>?> Read(string id)
    {
        if (Driver != "database")
            return await cache.Value.Get(id) is { } bytes ? JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(bytes) : null;

        var row = await Table().Where("id", id).First();
        if (row is null) return null;
        if (Convert.ToInt64(row["last_activity"]) <= Date.UtcNow.Subtract(Lifetime).ToUnixTimeSeconds())
        {
            await Table().Where("id", id).Where("last_activity", "<=", Date.UtcNow.Subtract(Lifetime).ToUnixTimeSeconds()).Delete();
            return null;
        }
        return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(row["payload"]!.ToString()!);
    }

    public async Task Write(string id, Dictionary<string, JsonElement> data, HttpContext context)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(data);
        if (Driver != "database")
        {
            await cache.Value.Put(id, payload, Lifetime);
            return;
        }

        await Table().Upsert(new
        {
            id,
            user_id = data.TryGetValue(AuthManager.SessionUserKey, out var user) ? user.GetString() : null,
            ip_address = context.Connection.RemoteIpAddress?.ToString(),
            user_agent = context.Request.Headers.UserAgent.ToString(),
            payload = Encoding.UTF8.GetString(payload),
            last_activity = Date.UtcNow.ToUnixTimeSeconds(),
        }, ["id"]);
        // Like Laravel's session lottery, prune expired sessions without a background worker.
        if (Random.Shared.Next(100) < 2)
            await Table().Where("last_activity", "<=", Date.UtcNow.Subtract(Lifetime).ToUnixTimeSeconds()).Delete();
    }

    public async Task Delete(string id)
    {
        if (Driver == "database") await Table().Where("id", id).Delete();
        else await cache.Value.Forget(id);
    }
}
