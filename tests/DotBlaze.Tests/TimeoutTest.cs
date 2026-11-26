using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

public class CooperativeSlowJob : Job, IShouldQueue
{
    public required string Key { get; init; }
    public override TimeSpan? Timeout => TimeSpan.FromMilliseconds(200);

    public override async Task Handle()
    {
        await Task.Delay(System.Threading.Timeout.Infinite, Cancellation);   // honours the token
        Probe.Record(Key, "finished");
    }

    public override Task Failed(Exception exception)
    {
        Probe.Record(Key, exception.GetType().Name);
        return Task.CompletedTask;
    }
}

public class StuckJob : Job, IShouldQueue
{
    public required string Key { get; init; }
    public override int Tries => 2;
    public override TimeSpan? Timeout => TimeSpan.FromMilliseconds(100);

    public override async Task Handle()
    {
        Probe.Record(Key, "started");
        await Task.Delay(TimeSpan.FromSeconds(3));   // ignores the token
    }
}

[Collection("database")]
public class TimeoutTest
{
    // A short grace makes the stuck-job tests fast; a job that honours the token gets a generous one, so a busy CI
    // machine that is slow to run the cancelled continuation does not look like a job that ignored it.
    static (Worker Worker, List<int> ExitCodes) WorkerOf(TestApp app, int graceMilliseconds = 300)
    {
        var worker = app.Services.GetRequiredService<Worker>();
        var exits = new List<int>();
        worker.TimeoutGrace = TimeSpan.FromMilliseconds(graceMilliseconds);
        worker.Exit = exits.Add;
        return (worker, exits);
    }

    static Task<List<FailedJobRecord>> Failed(TestApp app)
    {
        List<FailedJobRecord> failed = [];
        return app.Run(async () => failed = await ((QueueManager)ServiceScope.Current.GetRequiredService<IQueue>()).Failed().FailedJobs())
            .ContinueWith(_ => failed);
    }

    [Fact]
    public async Task Job_that_honours_the_token_fails_with_timeout_and_worker_keeps_running()
    {
        var app = await TestApp.Create();
        var key = Guid.NewGuid().ToString("N");
        var (worker, exits) = WorkerOf(app, graceMilliseconds: 5000);
        await app.Run(async () => await new CooperativeSlowJob { Key = key }.Dispatch());

        Assert.True(await worker.RunNext("default", exitOnStuckJob: true));

        Assert.Equal(["JobTimeoutException"], Probe.Of(key));
        Assert.Contains("exceeded its timeout of 0.2s.", Assert.Single(await Failed(app)).Exception);
        Assert.Empty(exits);
    }

    [Fact]
    public async Task Job_that_ignores_the_token_stops_queue_work_and_is_retried_later()
    {
        var app = await TestApp.Create();
        var key = Guid.NewGuid().ToString("N");
        var (worker, exits) = WorkerOf(app);
        await app.Run(async () => await new StuckJob { Key = key }.Dispatch());

        await worker.RunNext("default", exitOnStuckJob: true);

        Assert.Equal([1], exits);
        Assert.Empty(await Failed(app));                       // attempt 1 of 2: back on the queue
        Assert.True(await worker.RunNext("default", exitOnStuckJob: true));
        Assert.Equal(2, Probe.Of(key).Length);
    }

    [Fact]
    public async Task In_app_worker_does_not_exit_and_does_not_retry_a_stuck_job()
    {
        var app = await TestApp.Create();
        var key = Guid.NewGuid().ToString("N");
        var (worker, exits) = WorkerOf(app);
        await app.Run(async () => await new StuckJob { Key = key }.Dispatch());

        await worker.RunNext("default", exitOnStuckJob: false);

        Assert.Empty(exits);
        Assert.Contains("ignored the cancellation token", Assert.Single(await Failed(app)).Exception);
        Assert.False(await worker.RunNext("default"));         // not retried: it may still be running
    }

    [Fact]
    public async Task Worker_refuses_to_start_when_a_timeout_does_not_fit_in_retry_after()
    {
        var app = await TestApp.Create(new() { ["queue:connections:database:retry_after"] = "5" });
        var worker = app.Services.GetRequiredService<Worker>();   // default 10s grace + 0.2s > 5s

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            worker.Run(["default"], null, TimeSpan.Zero, CancellationToken.None, stopWhenEmpty: true));
        Assert.Contains("must be shorter than retry_after (5s)", error.Message);
        Assert.Contains("CooperativeSlowJob", error.Message);
    }

    [Fact]
    public async Task Http_requests_inside_a_job_stop_when_the_job_times_out()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            using var timeout = new CancellationTokenSource();
            Job.SetCurrentCancellation(timeout.Token);
            timeout.Cancel();
            Http.Fake();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Http.Retry(3, 10).Get("https://slow.test/"));
            Http.AssertSentCount(0);
        });
    }
}
