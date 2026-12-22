using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

/// <summary>Settings for a TestApp on Redis (DOTBLAZE_TEST_REDIS = host[:port]).</summary>
public static class RedisTestSettings
{
    public static string? Host => Environment.GetEnvironmentVariable("DOTBLAZE_TEST_REDIS");

    public static Dictionary<string, string?> For(string? prefix = null, Dictionary<string, string?>? extra = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["database:redis:default:url"] = Host,
            ["database:redis:default:prefix"] = prefix ?? $"dotblaze-test:{Guid.NewGuid():N}:",
            ["queue:default"] = "redis",
            ["queue:connections:redis:driver"] = "redis",
            ["queue:connections:redis:retry_after"] = "90",
            ["cache:default"] = "redis",
            ["cache:stores:redis:driver"] = "redis",
            ["cache:prefix"] = "cache:",
        };
        foreach (var (k, v) in extra ?? []) values[k] = v;
        return values;
    }
}

[Collection("database")]
public class CacheTest
{
    // The same behaviour is expected from every store.
    static async Task Exercise()
    {
        Assert.Null(await Cache.Get<string>("missing"));
        Assert.Equal("fallback", await Cache.Get("missing", "fallback"));

        await Cache.Put("user:1", new CachedUser("Ali", 3), TimeSpan.FromMinutes(5));
        Assert.Equal(new CachedUser("Ali", 3), await Cache.Get<CachedUser>("user:1"));
        Assert.True(await Cache.Has("user:1"));

        var calls = 0;
        Task<int> Compute() { calls++; return Task.FromResult(42); }
        Assert.Equal(42, await Cache.Remember("answer", TimeSpan.FromMinutes(1), Compute));
        Assert.Equal(42, await Cache.Remember("answer", TimeSpan.FromMinutes(1), Compute));
        Assert.Equal(1, calls);

        Assert.True(await Cache.Add("once", "first"));
        Assert.False(await Cache.Add("once", "second"));
        Assert.Equal("first", await Cache.Pull<string>("once"));
        Assert.True(await Cache.Missing("once"));

        Assert.Equal(1, await Cache.Increment("hits"));
        Assert.Equal(6, await Cache.Increment("hits", 5));
        Assert.Equal(4, await Cache.Decrement("hits", 2));
        Assert.Equal(4L, await Cache.Get<long>("hits"));

        var ttl = TimeSpan.FromMilliseconds(1200);
        await Cache.Put("short", 1, ttl);
        Assert.True(await Cache.Has("short"));
        if (Cache.Store().Name == "redis")
        {
            var remaining = await Redis.Connection().KeyTimeToLiveAsync("cache:short");
            Assert.NotNull(remaining);
            Assert.InRange(remaining.Value, TimeSpan.Zero, ttl);
        }
        // Redis runs on the server clock, which can drift relative to the test host.
        await Task.Delay(ttl);
        var wait = System.Diagnostics.Stopwatch.StartNew();
        while (wait.Elapsed < TimeSpan.FromSeconds(3) && await Cache.Has("short"))
            await Task.Delay(100);
        Assert.False(await Cache.Has("short"));

        Assert.True(await Cache.Forget("user:1"));
        await Cache.Forever("keep", "x");
        await Cache.Flush();
        Assert.False(await Cache.Has("keep"));

        var first = Cache.Lock("report", TimeSpan.FromSeconds(10));
        Assert.True(await first.Get());
        Assert.False(await Cache.Lock("report", TimeSpan.FromSeconds(10)).Get());
        Assert.False(await Cache.Lock("report", TimeSpan.FromSeconds(10)).Release());   // not the owner
        Assert.True(await Cache.Lock("report", TimeSpan.FromSeconds(10), first.Owner).Release());
        var ran = false;
        Assert.True(await Cache.Lock("report", TimeSpan.FromSeconds(10)).Get(() => { ran = true; return Task.CompletedTask; }));
        Assert.True(ran);
        await Cache.Lock("report", TimeSpan.FromSeconds(10)).Block(TimeSpan.FromSeconds(1), () => Task.CompletedTask);
    }

    static async Task ExerciseTags()
    {
        var both = Cache.Tags("posts", "users");
        await both.Put("list", "both", TimeSpan.FromMinutes(5));
        await Cache.Tags("users").Put("list", "users");
        await Cache.Put("list", "untagged");

        Assert.Equal("both", await Cache.Tags("users", "posts", "users").Get<string>("list"));   // any order
        Assert.Equal("users", await Cache.Tags("users").Get<string>("list"));
        Assert.Equal("untagged", await Cache.Get<string>("list"));
        Assert.True(await Cache.Tags("posts").Missing("list"));

        await Cache.Tags("posts").Flush();
        Assert.False(await both.Has("list"));
        Assert.Equal("users", await Cache.Tags("users").Get<string>("list"));
        Assert.Equal("untagged", await Cache.Get<string>("list"));

        Assert.True(await both.Add("once", 1));
        Assert.False(await both.Add("once", 2));
        Assert.Equal(3, await both.Increment("hits", 3));
        Assert.Equal(1, await both.Pull<int>("once"));
        Assert.True(await both.Forget("hits"));

        // A value computed from data that changed meanwhile must not survive the flush.
        Assert.Equal("old", await both.Remember("slow", TimeSpan.FromMinutes(5), async () =>
        {
            await Cache.Tags("users").Flush();
            return "old";
        }));
        Assert.Equal("new", await both.Remember("slow", TimeSpan.FromMinutes(5), () => Task.FromResult("new")));

        Assert.Throws<ArgumentException>(() => Cache.Tags());
        Assert.Throws<ArgumentException>(() => Cache.Tags(" "));
    }

    [Fact]
    public async Task Tags_on_the_memory_and_database_stores()
    {
        var app = await TestApp.Create(new() { ["cache:stores:database:driver"] = "database", ["cache:prefix"] = "test:" });
        await app.Run(ExerciseTags);
        app = await TestApp.Create(new() { ["cache:default"] = "database", ["cache:stores:database:driver"] = "database", ["cache:prefix"] = "test:" });
        await app.Run(ExerciseTags);
        // Processes that use a new tag at the same time agree on its ID.
        await Task.WhenAll(Enumerable.Range(0, 8).Select(i => app.Run(() => Cache.Tags("fresh").Put($"item{i}", i))));
        for (var i = 0; i < 8; i++) Assert.Equal(i, await app.Run(() => Cache.Tags("fresh").Get<int?>($"item{i}")));
    }

    [Fact]
    public async Task Tags_on_the_memory_store_do_not_keep_expired_items_after_a_flush()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var store = (MemoryCacheStore)Cache.Fake().Raw;
            var now = DateTimeOffset.UtcNow;
            Date.Freeze(now);
            await Cache.Tags("posts").Put("list", 1, TimeSpan.FromMinutes(5));
            await Cache.Tags("posts").Flush();
            Assert.Equal(2, store.Count);   // the tag's ID and the unreachable item
            Date.Freeze(now.AddMinutes(6));
            await Cache.Put("other", 1);
            Assert.Equal(2, store.Count);   // the tag's ID and "other"
        });
    }

    [IntegrationFact("DOTBLAZE_TEST_REDIS")]
    public async Task Tags_on_the_redis_store()
    {
        var app = await TestApp.Create(RedisTestSettings.For());
        await app.Run(ExerciseTags);
    }

    public sealed record CachedUser(string Name, int Posts);

    [Fact]
    public async Task Memory_store()
    {
        var app = await TestApp.Create();
        await app.Run(Exercise);
    }

    [Fact]
    public async Task Database_store()
    {
        var app = await TestApp.Create(new() { ["cache:default"] = "database", ["cache:stores:database:driver"] = "database", ["cache:prefix"] = "test:" });
        await app.Run(Exercise);
        // Concurrent increments stay exact.
        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => app.Run(() => Cache.Increment("parallel"))));
        Assert.Equal(10, await app.Run(() => Cache.Get<long>("parallel")));
        Assert.Equal(1, await app.Run(() => DB.Table("cache").Where("key", "test:parallel").Count()));
    }

    [Fact]
    public void Ulids_are_sortable_and_unique()
    {
        var ids = Enumerable.Range(0, 1000).Select(_ => Support.Str.Ulid()).ToList();
        Assert.All(ids, id => Assert.True(Support.Str.IsUlid(id)));
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal(ids, ids.Order(StringComparer.Ordinal));   // increasing, even within one millisecond
        Assert.False(Support.Str.IsUlid("not-a-ulid"));
        Assert.True(Support.Str.IsUuid(Support.Str.OrderedUuid()));
        var past = Support.UlidGenerator.Next(DateTimeOffset.FromUnixTimeMilliseconds(0));
        Assert.StartsWith("0000000000", past);
    }

    [Fact]
    public void Redis_named_connections_resolve_independent_databases_and_prefixes_offline()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["database:redis:default:host"] = "localhost",
            ["database:redis:jobs:database"] = "2",
            ["database:redis:jobs:prefix"] = "jobs:"
        }).Build();
        var connections = new Drivers.RedisConnections(config);
        Assert.Equal(0, connections.Database("default"));
        Assert.Empty(connections.Prefix("default"));
        Assert.Equal(2, connections.Database("jobs"));
        Assert.Equal("jobs:", connections.Prefix("jobs"));
        Assert.Throws<InvalidOperationException>(() => connections.Database("undefined"));
    }

    [IntegrationFact("DOTBLAZE_TEST_REDIS")]
    public async Task Redis_store()
    {
        var app = await TestApp.Create(RedisTestSettings.For());
        await app.Run(Exercise);
    }

    [IntegrationFact("DOTBLAZE_TEST_REDIS")]
    public async Task Redis_flush_removes_only_the_selected_cache_prefix()
    {
        var prefix = $"flush-test:{Guid.NewGuid():N}:";
        var first = await TestApp.Create(RedisTestSettings.For(prefix + "a:"));
        var second = await TestApp.Create(RedisTestSettings.For(prefix + "b:"));
        await second.Run(() => Cache.Put("same", "second", TimeSpan.FromMinutes(1)));
        await first.Run(async () =>
        {
            await Cache.Put("same", "first", TimeSpan.FromMinutes(1));
            await Redis.Connection().StringSetAsync("same", "raw", TimeSpan.FromMinutes(1));
            Assert.Equal("first", await Cache.Get<string>("same"));
            await Cache.Flush();
            Assert.False(await Cache.Has("same"));
            Assert.Equal("raw", (string?)await Redis.Connection().StringGetAsync("same"));
        });
        await second.Run(async () => Assert.Equal("second", await Cache.Pull<string>("same")));
    }

    [Fact]
    public async Task Fake_is_an_isolated_memory_cache()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            await Cache.Put("shared", 1);
            var fake = Cache.Fake();
            Assert.False(await Cache.Has("shared"));
            await Cache.Put("x", "y");
            Assert.Equal("y", await fake.Get<string>("x"));
        });
    }

    [Fact]
    public async Task Unknown_or_missing_drivers_are_clear_errors()
    {
        var app = await TestApp.Create(new() { ["cache:stores:files:driver"] = "files" });
        await app.Run(async () =>
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Cache.Store("files").Get<string>("x"));
            Assert.Contains("Unknown cache driver 'files'", error.Message);
        });
    }
}

[Collection("database")]
public class RedisQueueTest
{
    static string Key() => Guid.NewGuid().ToString("N");
    static Worker Worker(TestApp app) => app.Services.GetRequiredService<Worker>();
    static async Task Drain(TestApp app, string queue = "default") { while (await Worker(app).RunNext(queue)) { } }

    [IntegrationFact("DOTBLAZE_TEST_REDIS")]
    public async Task Runs_jobs_retries_fails_and_delays()
    {
        var app = await TestApp.Create(RedisTestSettings.For());
        var key = Key();
        await app.Run(async () =>
        {
            var author = await Author.Create(new { Name = "Redis", Password = "x" });
            await new RecordJob { Key = key, Author = author }.Dispatch();
            await new FlakyJob { Key = key }.Dispatch();
            await new AlwaysFailsJob { Key = key }.Dispatch();
            await new RecordJob { Key = key, Author = author }.Dispatch().Delay(TimeSpan.FromHours(1));
            await new RecordJob { Key = key, Author = author }.Dispatch().OnQueue("emails");

            var manager = (QueueManager)ServiceScope.Current.GetRequiredService<IQueue>();
            Assert.Equal(4, await manager.Workable().Size("default"));
        });

        await Drain(app);
        await Drain(app, "emails");
        Assert.Equal(["Redis#1", "Redis#1", "attempt 1", "attempt 2", "failed: boom"], Probe.Of(key).Order(StringComparer.Ordinal));

        await app.Run(async () =>
        {
            var manager = (QueueManager)ServiceScope.Current.GetRequiredService<IQueue>();
            Assert.Equal(1, await manager.Workable().Size("default"));   // only the delayed job is left
            var failed = Assert.Single(await manager.Failed().FailedJobs());
            Assert.Equal("redis", failed.Connection);
            Assert.Equal(1, await manager.Retry(null));                  // back onto the redis queue
        });
        Assert.True(await Worker(app).RunNext("default"));
    }

    [IntegrationFact("DOTBLAZE_TEST_REDIS")]
    public async Task Concurrent_workers_never_run_a_job_twice()
    {
        var app = await TestApp.Create(RedisTestSettings.For());
        var key = Key();
        await app.Run(async () =>
        {
            var author = await Author.Create(new { Name = "A", Password = "x" });
            for (var i = 0; i < 40; i++) await new RecordJob { Key = key, Author = author }.Dispatch();
        });

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => Drain(app))));
        Assert.Equal(40, Probe.Of(key).Length);
    }

    [IntegrationFact("DOTBLAZE_TEST_REDIS")]
    public async Task A_reserved_job_whose_worker_died_is_picked_up_after_retry_after()
    {
        var app = await TestApp.Create(RedisTestSettings.For(extra: new() { ["queue:connections:redis:retry_after"] = "1" }));
        await app.Run(async () =>
        {
            var manager = (QueueManager)ServiceScope.Current.GetRequiredService<IQueue>();
            await manager.Workable().Push("{}", "default", null);
            var reserved = await manager.Workable().Pop("default");   // a worker takes it and "dies"
            Assert.Equal(1, reserved!.Attempts);
            Assert.Null(await manager.Workable().Pop("default"));

            await Task.Delay(2100);
            var again = await manager.Workable().Pop("default");
            Assert.Equal(reserved.Id, again!.Id);
            Assert.Equal(2, again.Attempts);
            await manager.Workable().Delete(again);
            Assert.Equal(0, await manager.Workable().Size("default"));
        });
    }

    [IntegrationFact("DOTBLAZE_TEST_REDIS")]
    public async Task Rate_limiter_counts_are_shared_through_redis()
    {
        var prefix = $"dotblaze-test:{Guid.NewGuid():N}:";
        var a = await TestApp.Create(RedisTestSettings.For(prefix));
        var b = await TestApp.Create(RedisTestSettings.For(prefix));

        await a.Run(() => RateLimiter.Hit("login:shared", 60));
        await b.Run(() => RateLimiter.Hit("login:shared", 60));
        await a.Run(async () =>
        {
            Assert.Equal(2, await RateLimiter.Attempts("login:shared"));
            Assert.InRange(await RateLimiter.AvailableIn("login:shared"), 58, 60);
        });
    }

    [IntegrationFact("DOTBLAZE_TEST_REDIS")]
    public async Task Data_protection_keys_are_shared_through_redis()
    {
        var prefix = $"dotblaze-test:{Guid.NewGuid():N}:";
        var keys = new Dictionary<string, string?> { ["app:keys_driver"] = "redis", ["app:name"] = "SharedKeys" };
        var a = await TestApp.Create(RedisTestSettings.For(prefix, keys));   // each TestApp has its own folder
        var b = await TestApp.Create(RedisTestSettings.For(prefix, keys));

        string secret = "";
        await a.Run(() => { secret = Crypt.Encrypt("shared secret"); return Task.CompletedTask; });
        await b.Run(() => { Assert.Equal("shared secret", Crypt.Decrypt<string>(secret)); return Task.CompletedTask; });
    }

    [IntegrationFact("DOTBLAZE_TEST_REDIS")]
    public async Task Redis_facade_uses_the_connection_prefix()
    {
        var prefix = $"facade-test:{Guid.NewGuid():N}:";
        var app = await TestApp.Create(RedisTestSettings.For(prefix));
        await app.Run(async () =>
        {
            await Redis.Connection().StringSetAsync("greeting", "hi", TimeSpan.FromSeconds(30));
            using var connection = await StackExchange.Redis.ConnectionMultiplexer.ConnectAsync(RedisTestSettings.Host!);
            Assert.Equal("hi", (string?)await connection.GetDatabase().StringGetAsync(prefix + "greeting"));
        });
    }
}
