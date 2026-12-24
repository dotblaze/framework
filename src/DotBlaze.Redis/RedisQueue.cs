using System.Text.Json;
using Microsoft.Extensions.Configuration;
using StackExchange.Redis;

namespace DotBlaze.Drivers;

internal sealed class RedisQueueConnector(RedisConnections connections) : IQueueConnector
{
    public IWorkableQueue Connect(string connection, IConfigurationSection config) =>
        new RedisQueue(connections.Connection(config["connection"] ?? "default"), config.GetValue("retry_after", 90));
}

/// <summary>
/// Redis queue driver, with Laravel's layout: the list "queues:{name}" holds ready jobs, the sorted sets
/// "queues:{name}:delayed" and "queues:{name}:reserved" hold delayed jobs and jobs being worked on (scored by when
/// they become available again). Popping is one Lua script, so two workers never get the same job.
/// </summary>
internal sealed class RedisQueue(IDatabase redis, int retryAfterSeconds) : IWorkableQueue
{
    // Scores are Unix seconds. "Due" checks use the current second rounded down, and availability times are rounded up,
    // so a job never comes back early: reserved at 12.95s with retry_after 1 it is due at 14, not at 13 (50 ms later).
    static long Now => Date.UtcNow.ToUnixTimeSeconds();
    static long After(double seconds) =>
        seconds <= 0 ? Now : (long)Math.Ceiling(Date.UtcNow.ToUnixTimeMilliseconds() / 1000.0 + seconds);   // 0: due right away
    static RedisKey Ready(string queue) => "queues:" + queue;
    static RedisKey Delayed(string queue) => "queues:" + queue + ":delayed";
    static RedisKey Reserved(string queue) => "queues:" + queue + ":reserved";

    // The stored value wraps the payload with an id and the attempt count (incremented by the pop script).
    sealed record Stored(string Id, int Attempts, string Payload);

    const string PopScript = """
        local job = redis.call('lpop', KEYS[1])
        local reserved = false
        if job ~= false then
            reserved = cjson.decode(job)
            reserved['attempts'] = reserved['attempts'] + 1
            reserved = cjson.encode(reserved)
            redis.call('zadd', KEYS[2], ARGV[1], reserved)
        end
        return {job, reserved}
        """;

    // Move jobs whose time has come from a sorted set back to the ready list.
    const string MigrateScript = """
        local val = redis.call('zrangebyscore', KEYS[1], '-inf', ARGV[1])
        if next(val) ~= nil then
            redis.call('zremrangebyrank', KEYS[1], 0, #val - 1)
            for i = 1, #val, 100 do
                redis.call('rpush', KEYS[2], unpack(val, i, math.min(i + 99, #val)))
            end
        end
        return val
        """;

    const string ReleaseScript = """
        redis.call('zrem', KEYS[1], ARGV[1])
        redis.call('zadd', KEYS[2], ARGV[2], ARGV[1])
        return true
        """;

    public async Task Push(string payload, string queue, TimeSpan? delay)
    {
        var value = JsonSerializer.Serialize(new Stored(Guid.NewGuid().ToString("N"), 0, payload), Json);
        if (delay is { TotalSeconds: > 0 } d) await redis.SortedSetAddAsync(Delayed(queue), value, After(d.TotalSeconds));
        else await redis.ListRightPushAsync(Ready(queue), value);
    }

    public async Task<ReservedJob?> Pop(string queue)
    {
        var now = Now;
        await redis.ScriptEvaluateAsync(MigrateScript, [Delayed(queue), Ready(queue)], [now]);
        await redis.ScriptEvaluateAsync(MigrateScript, [Reserved(queue), Ready(queue)], [now]);

        var result = (RedisResult[])(await redis.ScriptEvaluateAsync(PopScript, [Ready(queue), Reserved(queue)], [After(retryAfterSeconds)]))!;
        if (result[0].IsNull) return null;
        var reserved = (string)result[1]!;
        var stored = JsonSerializer.Deserialize<Stored>(reserved, Json)!;
        return new ReservedJob(stored.Id, queue, stored.Payload, stored.Attempts) { Reservation = reserved };
    }

    public Task Delete(ReservedJob job) => redis.SortedSetRemoveAsync(Reserved(job.Queue), (string)job.Reservation!);

    public Task Release(ReservedJob job, int delaySeconds) =>
        redis.ScriptEvaluateAsync(ReleaseScript, [Reserved(job.Queue), Delayed(job.Queue)], [(string)job.Reservation!, After(delaySeconds)]);

    public async Task<long> Size(string queue) =>
        await redis.ListLengthAsync(Ready(queue)) + await redis.SortedSetLengthAsync(Delayed(queue)) + await redis.SortedSetLengthAsync(Reserved(queue));

    public async Task<long> Clear(string queue) => (long)await redis.ScriptEvaluateAsync("""
        local size = redis.call('llen', KEYS[1]) + redis.call('zcard', KEYS[2]) + redis.call('zcard', KEYS[3])
        redis.call('del', KEYS[1], KEYS[2], KEYS[3])
        return size
        """, [Ready(queue), Delayed(queue), Reserved(queue)]);

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
}
