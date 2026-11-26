using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

/// <summary>Records what jobs did; keyed by a per-test id so parallel tests do not mix.</summary>
public static class Probe
{
    public static readonly ConcurrentDictionary<string, ConcurrentQueue<string>> Runs = new();
    public static void Record(string key, string value) => Runs.GetOrAdd(key, _ => new()).Enqueue(value);
    public static string[] Of(string key) => Runs.TryGetValue(key, out var bag) ? [.. bag] : [];
}

public class RecordJob : Job, IShouldQueue
{
    public required string Key { get; init; }
    public required Author Author { get; init; }

    public override Task Handle()
    {
        Probe.Record(Key, $"{Author.Name}#{Attempts}");
        return Task.CompletedTask;
    }
}

public class FlakyJob : Job, IShouldQueue
{
    public required string Key { get; init; }
    public override int Tries => 2;

    public override Task Handle()
    {
        Probe.Record(Key, $"attempt {Attempts}");
        if (Attempts == 1) throw new InvalidOperationException("first attempt fails");
        return Task.CompletedTask;
    }
}

public class AlwaysFailsJob : Job, IShouldQueue
{
    public required string Key { get; init; }

    public override Task Handle() => throw new InvalidOperationException("boom");

    public override Task Failed(Exception exception)
    {
        Probe.Record(Key, "failed: " + exception.Message);
        return Task.CompletedTask;
    }
}

public class InlineJob : Job
{
    public required string Key { get; init; }

    public override Task Handle()
    {
        Probe.Record(Key, "inline");
        return Task.CompletedTask;
    }
}

public sealed record BookPublished(string Key, Book Book) : IEvent;

public class RecordPublished : Listener<BookPublished>
{
    public override Task Handle(BookPublished e)
    {
        Probe.Record(e.Key, "sync listener: " + e.Book.Title);
        return Task.CompletedTask;
    }
}

public class QueuedRecordPublished : Listener<BookPublished>, IShouldQueue
{
    public override Task Handle(BookPublished e)
    {
        Probe.Record(e.Key, "queued listener: " + e.Book.Title);
        return Task.CompletedTask;
    }
}

[Collection("database")]
public class QueueTest
{
    static string Key() => Guid.NewGuid().ToString("N");

    static Worker Worker(TestApp app) => app.Services.GetRequiredService<Worker>();

    static async Task Drain(TestApp app, string queue = "default")
    {
        while (await Worker(app).RunNext(queue)) { }
    }

    [Fact]
    public async Task Database_queue_runs_job_and_restores_models_by_id()
    {
        var app = await TestApp.Create();
        var key = Key();
        await app.Run(async () =>
        {
            var author = await Author.Create(new { Name = "Ali", Password = "x" });
            await new RecordJob { Key = key, Author = author }.Dispatch();
            author.Name = "Renamed before the job runs";
            await author.Save();
        });

        Assert.Empty(Probe.Of(key));
        await Drain(app);
        // The model is fetched again when the job runs, so it sees the latest data.
        Assert.Equal(["Renamed before the job runs#1"], Probe.Of(key));
        Assert.False(await Worker(app).RunNext("default"));
    }

    [Fact]
    public async Task Retries_then_succeeds()
    {
        var app = await TestApp.Create();
        var key = Key();
        await app.Run(async () => await new FlakyJob { Key = key }.Dispatch());

        Assert.True(await Worker(app).RunNext("default"));   // attempt 1 fails, released with 0s backoff
        Assert.True(await Worker(app).RunNext("default"));   // attempt 2 succeeds
        Assert.False(await Worker(app).RunNext("default"));
        Assert.Equal(["attempt 1", "attempt 2"], Probe.Of(key).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Permanent_failure_goes_to_failed_jobs_and_can_be_retried()
    {
        var app = await TestApp.Create();
        var key = Key();
        await app.Run(async () => await new AlwaysFailsJob { Key = key }.Dispatch());

        await Drain(app);
        Assert.Equal(["failed: boom"], Probe.Of(key));

        await app.Run(async () =>
        {
            var manager = (QueueManager)ServiceScope.Current.GetRequiredService<IQueue>();
            var failed = Assert.Single(await manager.Failed().FailedJobs());
            Assert.Contains("boom", failed.Exception);
            Assert.Equal("database", failed.Connection);

            Assert.Equal(1, await manager.Retry(null));
            Assert.Empty(await manager.Failed().FailedJobs());
        });
        Assert.True(await Worker(app).RunNext("default"));
    }

    [Fact]
    public async Task Delayed_and_named_queues()
    {
        var app = await TestApp.Create();
        var key = Key();
        await app.Run(async () =>
        {
            var author = await Author.Create(new { Name = "A", Password = "x" });
            await new RecordJob { Key = key, Author = author }.Dispatch().Delay(TimeSpan.FromHours(1));
            await new RecordJob { Key = key, Author = author }.Dispatch().OnQueue("emails");
        });

        Assert.False(await Worker(app).RunNext("default"));   // delayed: not available yet
        Assert.True(await Worker(app).RunNext("emails"));
        Assert.Single(Probe.Of(key));
    }

    [Fact]
    public async Task Concurrent_workers_never_run_a_job_twice()
    {
        var app = await TestApp.Create();
        var key = Key();
        await app.Run(async () =>
        {
            var author = await Author.Create(new { Name = "A", Password = "x" });
            for (var i = 0; i < 20; i++) await new RecordJob { Key = key, Author = author }.Dispatch();
        });

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => Drain(app))));
        Assert.Equal(20, Probe.Of(key).Length);
    }

    [Fact]
    public async Task Sync_driver_and_non_queued_jobs_run_immediately()
    {
        var app = await TestApp.Create(new() { ["queue:default"] = "sync" });
        var key = Key();
        await app.Run(async () =>
        {
            var author = await Author.Create(new { Name = "Sync", Password = "x" });
            await new RecordJob { Key = key, Author = author }.Dispatch();
            await new InlineJob { Key = key }.Dispatch();
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await new AlwaysFailsJob { Key = key }.Dispatch());
        });
        Assert.Equal(["Sync#1", "failed: boom", "inline"], Probe.Of(key).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Working_a_sync_connection_is_a_clear_error()
    {
        var app = await TestApp.Create(new() { ["queue:default"] = "sync" });
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Worker(app).RunNext("default"));
        Assert.Contains("uses the 'sync' driver", error.Message);
    }

    [Fact]
    public async Task Queue_fake_records_instead_of_pushing()
    {
        var app = await TestApp.Create();
        var key = Key();
        await app.Run(async () =>
        {
            var queue = Queue.Fake();
            var author = await Author.Create(new { Name = "A", Password = "x" });
            await new RecordJob { Key = key, Author = author }.Dispatch().OnQueue("emails");

            queue.AssertPushed<RecordJob>(j => j.Author.Id == author.Id);
            queue.AssertPushedOn<RecordJob>("emails");
            queue.AssertNotPushed<FlakyJob>();
            Assert.Throws<InvalidOperationException>(() => queue.AssertNothingPushed());
        });
        Assert.False(await Worker(app).RunNext("emails"));
    }

    [Fact]
    public async Task Events_run_sync_listeners_closures_and_queue_queued_listeners()
    {
        var app = await TestApp.Create();
        var key = Key();
        await app.Run(async () =>
        {
            Event.Listen<BookPublished>(e => { if (e.Key == key) Probe.Record(key, "closure"); });
            var author = await Author.Create(new { Name = "A", Password = "x" });
            var book = new Book { AuthorId = author.Id, Title = "DotBlaze" };
            await book.Save();
            await Event.Dispatch(new BookPublished(key, book));
        });

        Assert.Equal(["closure", "sync listener: DotBlaze"], Probe.Of(key).Order(StringComparer.Ordinal));
        await Drain(app);
        Assert.Contains("queued listener: DotBlaze", Probe.Of(key));
    }
}
