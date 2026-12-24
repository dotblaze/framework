using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

public class SecretJob : Job, IShouldQueue, IShouldBeEncrypted
{
    public required string Key { get; init; }
    public required string Secret { get; init; }
    public bool Fail { get; init; }

    public override Task Handle()
    {
        Probe.Record(Key, Secret);
        return Fail ? throw new InvalidOperationException("no") : Task.CompletedTask;
    }
}

public sealed record SecretEvent(string Key, string Secret);

public class SecretListener : Listener<SecretEvent>, IShouldQueue, IShouldBeEncrypted
{
    public override Task Handle(SecretEvent e) { Probe.Record(e.Key, e.Secret); return Task.CompletedTask; }
}

public class QueueBusyListener : Listener<QueueBusy>
{
    public override Task Handle(QueueBusy e) { Probe.Record("busy:" + e.Queue, $"{e.Connection}:{e.Size}"); return Task.CompletedTask; }
}

public class UnreliableJob : Job, IShouldQueue
{
    public required string Key { get; init; }
    public bool Other { get; init; }
    public static readonly HashSet<string> Healthy = [];
    public override int Tries => 10;
    public override IEnumerable<IJobMiddleware> Middleware() => [new ThrottlesExceptions(2, 300).By(Key).Backoff(30).When(e => e is HttpRequestException)];

    public override Task Handle()
    {
        Probe.Record(Key, "ran");
        if (Other) throw new InvalidOperationException("other");
        return Healthy.Contains(Key) ? Task.CompletedTask : throw new HttpRequestException("down");
    }
}

[Collection("database")]
public class QueueControlTest
{
    static string Key() => Guid.NewGuid().ToString("N");
    static Worker Worker(TestApp app) => app.Services.GetRequiredService<Worker>();

    static async Task<(int Code, string Output)> Call(TestApp app, params string[] args)
    {
        var output = new StringWriter();
        return (await Commands.Call(app.Services, args, output, output, default), output.ToString());
    }

    // The signals need a cache store that other processes can see.
    static async Task<TestApp> App()
    {
        var app = await TestApp.Create(new() { ["cache:default"] = "database" });
        await app.Run(() => Cache.Flush());
        return app;
    }

    [Fact]
    public async Task Restart_stops_a_worker_after_its_job()
    {
        var app = await App();
        await Call(app, "queue:restart");   // before the worker starts: no reason to stop
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var work = Worker(app).Run(["default"], null, TimeSpan.FromMilliseconds(50), stop.Token, options: new() { StopOnRestart = true });
        var inApp = Worker(app).Run(["default"], null, TimeSpan.FromMilliseconds(50), stop.Token);
        await Task.Delay(300);
        await app.Run(() => Cache.Flush());   // cache:clear is not a restart
        await Task.Delay(1300);
        Assert.False(work.IsCompleted);

        Assert.Equal(0, (await Call(app, "queue:restart")).Code);
        Assert.Equal(WorkerStopReason.Restart, await work);
        await Task.Delay(1200);
        Assert.False(inApp.IsCompleted);
        stop.Cancel();
        Assert.Equal(WorkerStopReason.Stopped, await inApp);
    }

    [Fact]
    public async Task Paused_queues_keep_their_jobs()
    {
        var app = await App();
        var key = Key();
        await app.Run(async () =>
        {
            await new CountJob { Key = key }.Dispatch().OnQueue("emails");
            await new CountJob { Key = key }.Dispatch().OnQueue("other");
        });
        Task Work() => Worker(app).Run(["emails", "other"], null, TimeSpan.Zero, default, stopWhenEmpty: true);

        Assert.Equal(0, (await Call(app, "queue:pause", "database:emails")).Code);
        Assert.Contains("paused", (await Call(app, "queue:monitor", "emails")).Output);
        await Work();
        Assert.Single(Probe.Of(key));   // only the job on "other"

        await app.Run(async () =>
        {
            Assert.True(await Queue.IsPaused("emails"));
            Assert.False(await Queue.IsPaused("other"));
            Assert.False(await Queue.IsPaused("emails", "redis"));
        });
        await Call(app, "queue:pause", "--all");
        Assert.Contains("still paused", (await Call(app, "queue:continue", "emails")).Output);
        await Work();
        Assert.Single(Probe.Of(key));
        await Call(app, "queue:continue", "--all");
        await Work();
        Assert.Equal(2, Probe.Of(key).Length);

        await app.Run(async () =>
        {
            await Queue.Pause("emails", duration: TimeSpan.FromSeconds(1));
            Assert.True(await Queue.IsPaused("emails"));
            await Task.Delay(2100);
            Assert.False(await Queue.IsPaused("emails"));
        });
        foreach (var wrong in new string[][] { ["queue:pause"], ["queue:pause", "a", "--all"], ["queue:pause", "a", "--for=x"], ["queue:continue"] })
            Assert.Equal(1, (await Call(app, wrong)).Code);
    }

    [Fact]
    public async Task Signals_need_a_shared_cache_and_their_failure_does_not_stop_jobs()
    {
        var app = await TestApp.Create();
        foreach (var command in new string[][] { ["queue:restart"], ["queue:pause", "a"], ["queue:continue", "a"] })
        {
            var (code, output) = await Call(app, command);
            Assert.Equal(1, code);
            Assert.Contains("memory", output);
        }

        var broken = await TestApp.Create(new() { ["cache:default"] = "nonsense" });
        var key = Key();
        await broken.Run(async () => await new CountJob { Key = key }.Dispatch());
        Assert.Equal(WorkerStopReason.Empty, await Worker(broken).Run(["default"], null, TimeSpan.Zero, default, stopWhenEmpty: true));
        Assert.Single(Probe.Of(key));
    }

    [Fact]
    public async Task Clear_forget_and_monitor()
    {
        var app = await App();
        var queue = "q" + Key()[..8];
        await app.Run(async () =>
        {
            for (var i = 0; i < 2; i++) await new CountJob { Key = "x" }.Dispatch().OnQueue(queue);
            await new CountJob { Key = "x" }.Dispatch().OnQueue(queue).Delay(TimeSpan.FromHours(1));
            await new CountJob { Key = "x" }.Dispatch();
            await new AlwaysFailsJob { Key = "x" }.Dispatch().OnQueue("failing");
        });
        Assert.Contains("OK", (await Call(app, "queue:monitor", $"{queue},default", "--max=4")).Output);
        Assert.Empty(Probe.Of("busy:" + queue));
        Assert.Contains("BUSY", (await Call(app, "queue:monitor", $"database:{queue}", "--max=3")).Output);
        Assert.Equal(["database:3"], Probe.Of("busy:" + queue));

        Assert.Contains("3 job(s)", (await Call(app, "queue:clear", "--queue=" + queue)).Output);
        Assert.Contains("1 job(s)", (await Call(app, "queue:clear", "database")).Output);   // the connection's default queue

        while (await Worker(app).RunNext("failing")) { }
        var id = await app.Run(async () => (await QueueTargets.Manager.Failed().FailedJobs()).Single().Id);
        Assert.Equal(1, (await Call(app, "queue:forget", (id + 1).ToString())).Code);
        Assert.Equal(0, (await Call(app, "queue:forget", id.ToString())).Code);
        Assert.Equal(1, (await Call(app, "queue:forget", id.ToString())).Code);
    }

    [IntegrationFact("DOTBLAZE_TEST_REDIS")]
    public async Task Clear_deletes_waiting_delayed_and_reserved_jobs_from_redis()
    {
        var app = await TestApp.Create(RedisTestSettings.For());
        await app.Run(async () =>
        {
            var queue = QueueTargets.Manager.Workable();
            await queue.Push("{}", "default", null);
            await queue.Push("{}", "default", null);
            await queue.Push("{}", "default", TimeSpan.FromHours(1));
            await queue.Push("{}", "other", null);
            await queue.Pop("default");
            Assert.Equal(3, await queue.Clear("default"));
            Assert.Equal(0, await queue.Size("default"));
            Assert.Equal(1, await queue.Size("other"));
        });
    }

    [Fact]
    public async Task Encrypted_jobs_and_listeners_are_unreadable_on_the_queue()
    {
        var app = await App();
        var key = Key();
        await app.Run(async () =>
        {
            await Bus.Chain(new SecretJob { Key = key, Secret = "s3cret-1" }, new SecretJob { Key = key, Secret = "s3cret-2", Fail = true }).Dispatch();
            await Event.Dispatch(new SecretEvent(key, "s3cret-3"));
            foreach (var payload in await DB.Table("jobs").Pluck("payload")) Assert.DoesNotContain("s3cret", payload!.ToString());
        });
        while (await Worker(app).RunNext("default")) { }
        Assert.Equal(["s3cret-1", "s3cret-2", "s3cret-3"], Probe.Of(key).Order());

        await app.Run(async () =>
        {
            Assert.DoesNotContain("s3cret", (await QueueTargets.Manager.Failed().FailedJobs()).Single().Payload);
            await QueueTargets.Manager.Retry(null);
        });
        while (await Worker(app).RunNext("default")) { }
        Assert.Equal(2, Probe.Of(key).Count(x => x == "s3cret-2"));
    }

    [Fact]
    public async Task ThrottlesExceptions_makes_jobs_wait_for_a_failing_service()
    {
        var app = await App();
        var key = Key();
        async Task<long> Delay() => (await app.Run(() => DB.Table("jobs").Pluck("available_at"))).Select(Convert.ToInt64).Max() - Date.UtcNow.ToUnixTimeSeconds();
        async Task Again()
        {
            await app.Run(() => DB.Table("jobs").Update(new { available_at = 0L }));
            Assert.True(await Worker(app).RunNext("default"));
        }

        await app.Run(async () => await new UnreliableJob { Key = key }.Dispatch());
        await Again();
        Assert.InRange(await Delay(), 25, 31);     // the first exception: the backoff
        await Again();
        Assert.InRange(await Delay(), 280, 301);   // the limit: until the window ends
        await Again();
        Assert.Equal(2, Probe.Of(key).Length);     // the third time it did not run

        await app.Run(() => RateLimiter.Clear("job-exceptions:" + key));
        await Again();
        lock (UnreliableJob.Healthy) UnreliableJob.Healthy.Add(key);
        await Again();
        Assert.Equal(0, await app.Run(() => DB.Table("jobs").Count()));
        Assert.Equal(0, await app.Run(() => RateLimiter.Attempts("job-exceptions:" + key)));   // a success resets the count

        // Exceptions that When() excludes take the normal path.
        await app.Run(async () => await new UnreliableJob { Key = key, Other = true }.Dispatch());
        await Again();
        Assert.Equal(0, await app.Run(() => RateLimiter.Attempts("job-exceptions:" + key)));
    }
}
