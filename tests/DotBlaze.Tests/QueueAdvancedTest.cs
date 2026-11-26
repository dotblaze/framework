using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

public class StepJob : Job, IShouldQueue
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public bool Fail { get; init; }

    public override async Task Handle()
    {
        if (await BatchCancelled()) { Probe.Record(Key, Name + ":skipped"); return; }
        if (Fail) throw new InvalidOperationException(Name + " failed");
        var batch = await Batch();
        Probe.Record(Key, batch is null ? Name : $"{Name}@{batch.Name}");
    }
}

/// <summary>A batch callback: records that it ran.</summary>
public class NoteJob : Job, IShouldQueue
{
    public required string Key { get; init; }
    public required string Name { get; init; }

    public override async Task Handle() => Probe.Record(Key, $"{Name}@{(await Batch())?.Name}");
}

public class UniqueJob : Job, IShouldQueue, IShouldBeUnique
{
    public required string Key { get; init; }
    public required string Target { get; init; }
    public override string UniqueId => Target;

    public override Task Handle()
    {
        Probe.Record(Key, "unique:" + Target);
        return Task.CompletedTask;
    }
}

public class LimitedJob : Job, IShouldQueue
{
    public required string Key { get; init; }
    public override int Tries => 5;
    public override IEnumerable<IJobMiddleware> Middleware() => [new RateLimited(Key, 1, 60), Skip.When(() => Key.EndsWith("skip"))];

    public override Task Handle()
    {
        Probe.Record(Key, "ran");
        return Task.CompletedTask;
    }
}

public class ReleasingJob : Job, IShouldQueue
{
    public required string Key { get; init; }
    public override int Tries => 2;

    public override Task Handle()
    {
        Probe.Record(Key, "attempt " + Attempts);
        Release();
        return Task.CompletedTask;
    }

    public override Task Failed(Exception exception)
    {
        Probe.Record(Key, exception.GetType().Name);
        return Task.CompletedTask;
    }
}

public sealed record OrderPlaced(string Key);

public class QueuedWithOptions : Listener<OrderPlaced>, IShouldQueue
{
    public override string? Queue => "listeners";
    public override int Tries => 3;
    public override bool ShouldQueue(OrderPlaced e) => !e.Key.EndsWith("skip");

    public override Task Handle(OrderPlaced e) => throw new InvalidOperationException("listener failed");

    public override Task Failed(OrderPlaced e, Exception exception)
    {
        Probe.Record(e.Key, "listener failed: " + exception.Message);
        return Task.CompletedTask;
    }
}

[Collection("database")]
public class QueueAdvancedTest
{
    static string Key() => Guid.NewGuid().ToString("N");

    static async Task Drain(TestApp app, string queue = "default")
    {
        var worker = app.Services.GetRequiredService<Worker>();
        while (await worker.RunNext(queue)) { }
    }

    static Task<long> Jobs(TestApp app, string queue = "default") => app.Run(() => DB.Table("jobs").Where("queue", queue).Count());

    [Fact]
    public async Task Chains_run_in_order_and_stop_at_a_failure()
    {
        var app = await TestApp.Create();
        var key = Key();
        await app.Run(() => Bus.Chain(new StepJob { Key = key, Name = "one" }, new StepJob { Key = key, Name = "two" }, new StepJob { Key = key, Name = "three" }).Dispatch());
        Assert.Equal(1, await Jobs(app));   // only the first job is on the queue
        await Drain(app);
        Assert.Equal(["one", "two", "three"], Probe.Of(key).Reverse());

        var failing = Key();
        await app.Run(() => Bus.Chain(new StepJob { Key = failing, Name = "a" }, new StepJob { Key = failing, Name = "b", Fail = true }, new StepJob { Key = failing, Name = "c" })
            .Catch(new StepJob { Key = failing, Name = "caught" }).Dispatch());
        await Drain(app);
        Assert.Equal(["a", "caught"], Probe.Of(failing).Reverse());
    }

    [Fact]
    public async Task Batches_track_progress_and_run_their_callbacks()
    {
        var app = await TestApp.Create();
        var key = Key();
        var batch = await app.Run(() => Bus.Batch(new StepJob { Key = key, Name = "a" }, new StepJob { Key = key, Name = "b" })
            .Named("import").Then(new NoteJob { Key = key, Name = "then" }).Finally(new NoteJob { Key = key, Name = "finally" }).Dispatch());
        Assert.Equal((2, 2, 0), (batch.TotalJobs, batch.PendingJobs, batch.Progress));

        await Drain(app);
        var done = (await app.Run(() => Bus.FindBatch(batch.Id)))!;
        Assert.True(done.Finished);
        Assert.Equal(100, done.Progress);
        Assert.Equal(["a@import", "b@import", "finally@import", "then@import"], Probe.Of(key).Order());

        // A failure cancels the batch: catch runs once, then does not, finally does, later jobs see the cancellation.
        var failing = Key();
        var second = await app.Run(() => Bus.Batch(
                new StepJob { Key = failing, Name = "x", Fail = true }, new StepJob { Key = failing, Name = "y" })
            .Named("risky").Catch(new NoteJob { Key = failing, Name = "catch" }).Then(new NoteJob { Key = failing, Name = "then" })
            .Finally(new NoteJob { Key = failing, Name = "finally" }).Dispatch());
        await Drain(app);
        var state = (await app.Run(() => Bus.FindBatch(second.Id)))!;
        Assert.True(state.Cancelled);
        Assert.True(state.Finished);
        Assert.Equal(1, state.FailedJobs);
        Assert.Single(state.FailedJobIds);
        Assert.Equal(["catch@risky", "finally@risky", "y:skipped"], Probe.Of(failing).Order());

        // AllowFailures keeps it going; Add puts more jobs in.
        var tolerant = Key();
        var third = await app.Run(() => Bus.Batch(new StepJob { Key = tolerant, Name = "p", Fail = true }).AllowFailures()
            .Finally(new NoteJob { Key = tolerant, Name = "finally" }).Dispatch());
        await app.Run(() => third.Add(new StepJob { Key = tolerant, Name = "q" }));
        await Drain(app);
        var tolerated = (await app.Run(() => Bus.FindBatch(third.Id)))!;
        Assert.False(tolerated.Cancelled);
        Assert.Equal((2, 1), (tolerated.TotalJobs, tolerated.FailedJobs));
        Assert.Equal(["finally@", "q@"], Probe.Of(tolerant).Order());   // an unnamed batch

        // An empty batch finishes right away.
        var empty = await app.Run(() => Bus.Batch().Dispatch());
        Assert.True(empty.Finished);
    }

    [Fact]
    public async Task Unique_jobs_are_pushed_once_until_processed()
    {
        var app = await TestApp.Create();
        var key = Key();
        await app.Run(async () =>
        {
            await new UniqueJob { Key = key, Target = "a" }.Dispatch();
            await new UniqueJob { Key = key, Target = "a" }.Dispatch();   // ignored
            await new UniqueJob { Key = key, Target = "b" }.Dispatch();
        });
        Assert.Equal(2, await Jobs(app));
        await Drain(app);
        Assert.Equal(["unique:a", "unique:b"], Probe.Of(key).Order());

        await app.Run(async () => await new UniqueJob { Key = key, Target = "a" }.Dispatch());   // the lock was released
        Assert.Equal(1, await Jobs(app));
    }

    [Fact]
    public async Task Middleware_release_and_max_attempts()
    {
        var app = await TestApp.Create();
        var key = Key();
        await app.Run(async () =>
        {
            await new LimitedJob { Key = key }.Dispatch();
            await new LimitedJob { Key = key }.Dispatch();   // over the limit: released for later
            await new LimitedJob { Key = key + "skip" }.Dispatch();
        });
        await Drain(app);
        Assert.Equal(["ran"], Probe.Of(key));
        Assert.Equal(1, await Jobs(app));                  // the second one waits for the window
        Assert.Empty(Probe.Of(key + "skip"));

        var releasing = Key();
        await app.Run(async () => await new ReleasingJob { Key = releasing }.Dispatch());
        var worker = app.Services.GetRequiredService<Worker>();
        await worker.RunNext("default");
        await worker.RunNext("default");
        await worker.RunNext("default");                   // third attempt > Tries (2): failed without running
        Assert.Equal(["attempt 1", "attempt 2", "MaxAttemptsExceededException"], Probe.Of(releasing).Reverse());
        Assert.Equal(1, await app.Run(() => DB.Table("failed_jobs").Count()));
    }

    [Fact]
    public async Task After_commit_jobs_wait_for_the_transaction()
    {
        var app = await TestApp.Create();
        var key = Key();
        await app.Run(async () =>
        {
            var author = await Author.Create(new { Name = "Ali", Password = "x" });
            await DB.Transaction(async () =>
            {
                await new RecordJob { Key = key, Author = author }.Dispatch().AfterCommit();
                Assert.Equal(0, await DB.Table("jobs").Count());
            });
            Assert.Equal(1, await DB.Table("jobs").Count());

            await Assert.ThrowsAsync<InvalidOperationException>(() => DB.Transaction(async () =>
            {
                await new RecordJob { Key = key, Author = author }.Dispatch().AfterCommit();
                throw new InvalidOperationException("rollback");
            }));
            Assert.Equal(1, await DB.Table("jobs").Count());
        });

        var configured = await TestApp.Create(new() { ["queue:connections:database:after_commit"] = "true" });
        await configured.Run(async () =>
        {
            var author = await Author.Create(new { Name = "Ali", Password = "x" });
            await DB.Transaction(async () =>
            {
                await new RecordJob { Key = key, Author = author }.Dispatch();
                Assert.Equal(0, await DB.Table("jobs").Count());
                await new RecordJob { Key = key, Author = author }.Dispatch().BeforeCommit();
                Assert.Equal(1, await DB.Table("jobs").Count());
            });
            Assert.Equal(2, await DB.Table("jobs").Count());
        });
    }

    [Fact]
    public async Task Queued_listeners_choose_their_queue_tries_and_handle_failure()
    {
        var app = await TestApp.Create();
        var key = Key();
        await app.Run(async () =>
        {
            await Event.Dispatch(new OrderPlaced(key));
            await Event.Dispatch(new OrderPlaced(key + "skip"));
        });
        Assert.Equal(1, await Jobs(app, "listeners"));
        await Drain(app, "listeners");
        await Drain(app, "listeners");
        await Drain(app, "listeners");
        Assert.Equal(["listener failed: listener failed"], Probe.Of(key));   // after 3 tries
    }

    [Fact]
    public async Task Bus_fake_records_chains_and_batches()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var bus = Bus.Fake();
            await Bus.Chain(new StepJob { Key = "k", Name = "1" }, new InlineJob { Key = "k" }).Dispatch();
            await Bus.Batch(new StepJob { Key = "k", Name = "2" }).Named("nightly").Dispatch();
            await new StepJob { Key = "k", Name = "3" }.Dispatch();

            bus.AssertChained(typeof(StepJob), typeof(InlineJob));
            bus.AssertBatched(b => b.Name == "nightly" && b.Jobs.Count == 1);
            bus.AssertDispatched<StepJob>(j => j.Name == "3");
            Assert.Throws<InvalidOperationException>(() => bus.AssertChained(typeof(InlineJob)));
        });
    }
}
