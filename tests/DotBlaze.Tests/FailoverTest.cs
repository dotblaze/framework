using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

/// <summary>A cache store and queue driver that can be switched off.</summary>
public sealed class FlakyDriver : ICacheConnector, IQueueConnector, IWorkableQueue
{
    public bool Down { get; set; }
    public int Calls { get; set; }
    public List<string> Pushed { get; } = [];
    readonly MemoryCacheStore memory = new();

    public ICacheStore Connect(string store, IConfigurationSection config, string prefix) => Down ? throw new IOException("down") : new Store(this);
    public IWorkableQueue Connect(string connection, IConfigurationSection config) => this;
    public Task Push(string payload, string queue, TimeSpan? delay)
    {
        if (Down) throw new IOException("down");
        Pushed.Add(queue);
        return Task.CompletedTask;
    }
    public Task<ReservedJob?> Pop(string queue) => Task.FromResult<ReservedJob?>(null);
    public Task Delete(ReservedJob job) => Task.CompletedTask;
    public Task Release(ReservedJob job, int delaySeconds) => Task.CompletedTask;
    public Task<long> Size(string queue) => Task.FromResult((long)Pushed.Count);

    sealed class Store(FlakyDriver owner) : ICacheStore
    {
        MemoryCacheStore Inner { get { owner.Calls++; return owner.Down ? throw new IOException("down") : owner.memory; } }
        public Task<byte[]?> Get(string key) => Inner.Get(key);
        public Task Put(string key, byte[] value, TimeSpan? ttl) => Inner.Put(key, value, ttl);
        public Task<bool> Add(string key, byte[] value, TimeSpan? ttl) => Inner.Add(key, value, ttl);
        public Task<long> Increment(string key, long by) => Inner.Increment(key, by);
        public Task<bool> Forget(string key) => Inner.Forget(key);
        public Task Flush() => Inner.Flush();
        public Task<bool> AcquireLock(string name, string owner1, TimeSpan ttl) => Inner.AcquireLock(name, owner1, ttl);
        public Task<bool> ReleaseLock(string name, string owner1) => Inner.ReleaseLock(name, owner1);
    }
}

public interface IVideoJob;
public class EncodeVideo : CountJob, IVideoJob;
public class EncodeAudio : CountJob;
public class RoutedListener : Listener<OrderPlaced>, IShouldQueue
{
    public override bool ShouldQueue(OrderPlaced e) => e.Key.StartsWith("route:");
    public override Task Handle(OrderPlaced e) => Task.CompletedTask;
}

[Collection("database")]
public class FailoverTest
{
    static string Key() => Guid.NewGuid().ToString("N");

    static Task<TestApp> App(FlakyDriver flaky, Dictionary<string, string?>? extra = null) => TestApp.Create(new Dictionary<string, string?>(extra ?? [])
    {
        ["cache:default"] = "safe",
        ["cache:stores:safe:driver"] = "failover",
        ["cache:stores:safe:stores:0"] = "flaky",
        ["cache:stores:safe:stores:1"] = "database",
        ["cache:stores:flaky:driver"] = "flaky",
        ["queue:default"] = "safe",
        ["queue:connections:safe:driver"] = "failover",
        ["queue:connections:safe:connections:0"] = "flaky",
        ["queue:connections:safe:connections:1"] = "database",
        ["queue:connections:flaky:driver"] = "flaky",
    }, services =>
    {
        services.AddKeyedSingleton<ICacheConnector>("flaky", flaky);
        services.AddKeyedSingleton<IQueueConnector>("flaky", flaky);
    });

    [Fact]
    public async Task Cache_uses_the_next_store_and_rests_the_failing_one()
    {
        var flaky = new FlakyDriver { Down = true };   // down from the start: not even connecting works
        var app = await App(flaky);
        await app.Run(async () =>
        {
            var events = Event.Fake();
            await Cache.Store("database").Flush();
            await Cache.Put("a", 1);
            Assert.Equal(1, await Cache.Store("database").Get<int>("a"));
            Assert.Equal(1, await Cache.Get<int>("a"));
            Assert.True(await Cache.Touch("a", TimeSpan.FromMinutes(1)));
            Assert.Single(events.Dispatched<CacheFailedOver>());

            var held = Cache.Lock("job", TimeSpan.FromMinutes(1));
            Assert.True(await held.Get());

            flaky.Down = false;
            Assert.Equal(1, await Cache.Get<int>("a"));   // still resting
            Assert.Equal(0, flaky.Calls);
            await Task.Delay(5100);
            Assert.Null(await Cache.Get<int?>("a"));      // back on the first store
            Assert.True(await held.Release());            // but the lock was in the second
            await Cache.Put("b", 2);
            Assert.Equal(2, await Cache.Store("flaky").Get<int>("b"));

            flaky.Down = true;
            await Cache.Flush();
            Assert.Null(await Cache.Store("database").Get<int?>("a"));
            Assert.Equal(2, events.Dispatched<CacheFailedOver>().Count());   // a new outage
        });
    }

    [Fact]
    public async Task Queue_pushes_to_the_next_connection()
    {
        var flaky = new FlakyDriver();
        var app = await App(flaky);
        await app.Run(async () =>
        {
            var events = Event.Fake();
            await new CountJob { Key = "x" }.Dispatch();
            Assert.Equal(["default"], flaky.Pushed);
            flaky.Down = true;
            await new CountJob { Key = "x" }.Dispatch().OnQueue("emails");
            Assert.Equal(1, await DB.Table("jobs").Where("queue", "emails").Count());
            var failed = Assert.Single(events.Dispatched<QueueFailedOver>());
            Assert.Equal(("flaky", "emails", "CountJob"), (failed.Connection, failed.Queue, failed.Job));
            Assert.Contains("flaky, database", Assert.Throws<InvalidOperationException>(() => QueueTargets.Manager.Workable()).Message);
        });
    }

    [Fact]
    public async Task A_job_that_fails_on_the_sync_connection_does_not_run_again()
    {
        var app = await App(new() { Down = true }, new() { ["queue:connections:safe:connections:2"] = "database" });
        var sync = await TestApp.Create(new()
        {
            ["queue:default"] = "safe", ["queue:connections:safe:driver"] = "failover",
            ["queue:connections:safe:connections:0"] = "sync", ["queue:connections:safe:connections:1"] = "database",
        });
        var key = Key();
        await sync.Run(async () =>
        {
            await Assert.ThrowsAnyAsync<Exception>(async () => await new AlwaysFailsJob { Key = key }.Dispatch());
            Assert.Equal(0, await DB.Table("jobs").Count());
        });

        foreach (var settings in new Dictionary<string, string?>[]
        {
            new() { ["cache:stores:x:driver"] = "failover", ["cache:default"] = "x" },
            new() { ["cache:stores:x:driver"] = "failover", ["cache:default"] = "x", ["cache:stores:x:stores:0"] = "x" },
        })
        {
            var wrong = await TestApp.Create(settings);
            await wrong.Run(async () => await Assert.ThrowsAsync<InvalidOperationException>(() => Cache.Get<int>("a")));
        }
    }

    [Fact]
    public async Task Routes_choose_the_queue_and_connection_of_a_job_class()
    {
        var app = await TestApp.Create(new() { ["queue:default"] = "sync" });
        await app.Run(async () =>
        {
            Queue.Route<CountJob>(queue: "counts", connection: "database");
            Queue.Route<IVideoJob>(queue: "video");
            Queue.Route<EncodeAudio>(queue: "audio", connection: "database");
            Queue.Route<RoutedListener>(queue: "listening", connection: "database");
            Assert.Throws<ArgumentException>(() => Queue.Route<CountJob>());
            async Task<string> Last() => (await DB.Table("jobs").OrderByDesc("id").First())!["queue"]!.ToString()!;

            await new CountJob { Key = "x" }.Dispatch();
            Assert.Equal("counts", await Last());
            await new EncodeAudio { Key = "x" }.Dispatch();
            Assert.Equal("audio", await Last());
            await new EncodeVideo { Key = "x" }.Dispatch();   // the base class comes before an interface
            Assert.Equal("counts", await Last());
            await new EncodeAudio { Key = "x" }.Dispatch().OnQueue("urgent");
            Assert.Equal("urgent", await Last());
            await Event.Dispatch(new OrderPlaced("route:skip"));
            Assert.Equal("listening", await Last());

            await DB.Table("jobs").Delete();
            await Bus.Chain(new CountJob { Key = "x" }, new EncodeAudio { Key = "x" }).Dispatch();
            Assert.Equal("counts", await Last());
        });
        Assert.True(await app.Services.GetRequiredService<Worker>().RunNext("counts", "database"));
        await app.Run(async () =>
        {
            Assert.Equal("audio", (await DB.Table("jobs").First())!["queue"]);
            var fake = Queue.Fake();
            await new EncodeAudio { Key = "x" }.Dispatch();
            fake.AssertPushedOn<EncodeAudio>("audio");
        });
    }

    [Fact]
    public async Task Touch_changes_only_the_expiry()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            foreach (var store in new[] { Cache.Store("memory"), Cache.Store("database") }) await Touches(store);
            var tagged = Cache.Tags("t");
            await tagged.Put("x", 1);
            Assert.True(await tagged.Touch("x", TimeSpan.FromMilliseconds(200)));
        });
    }

    [IntegrationFact("DOTBLAZE_TEST_REDIS")]
    public async Task Touch_works_on_redis()
    {
        var app = await TestApp.Create(RedisTestSettings.For());
        await app.Run(() => Touches(Cache.Store("redis")));
    }

    static async Task Touches(CacheRepository store)
    {
        await store.Put("t", "value", TimeSpan.FromMilliseconds(400));
        Assert.True(await store.Touch("t", TimeSpan.FromSeconds(30)));
        Assert.True(await store.Touch("t", TimeSpan.FromSeconds(30)));
        await Task.Delay(600);
        Assert.Equal("value", await store.Get<string>("t"));
        Assert.True(await store.Touch("t"));   // forever
        Assert.True(await store.Touch("t"));
        Assert.True(await store.Touch("t", TimeSpan.FromMilliseconds(50)));
        await Task.Delay(300);
        Assert.False(await store.Touch("t", TimeSpan.FromSeconds(30)));
        Assert.False(await store.Touch("missing"));
    }
}
