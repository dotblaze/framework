using System.Runtime.CompilerServices;
using System.Text.Json;

namespace DotBlaze;

/// <summary>Laravel's <c>Bus</c>: job chains and batches.</summary>
public static class Bus
{
    static IBus Dispatcher => Facade.Resolve<IBus>();

    /// <summary>Jobs that run one after another; when one fails for good, the rest are not run.</summary>
    public static PendingChain Chain(params Job[] jobs) => new(jobs);
    public static PendingChain Chain(IEnumerable<Job> jobs) => new([.. jobs]);

    /// <summary>Jobs that run in parallel and report progress together, with callbacks when they are done.</summary>
    public static PendingBatch Batch(params Job[] jobs) => new(jobs);
    public static PendingBatch Batch(IEnumerable<Job> jobs) => new([.. jobs]);

    /// <summary>A batch by its id, or null.</summary>
    public static Task<Batch?> FindBatch(string id) => Facade.Resolve<BatchRepository>().Find(id);

    /// <summary>Dispatch a job (same as <c>job.Dispatch()</c>).</summary>
    public static async Task Dispatch(Job job) => await job.Dispatch();

    /// <summary>Record chains and batches (and pushed jobs) instead of running them.</summary>
    public static BusFake Fake()
    {
        var fake = new BusFake();
        Facade.Swap<IBus>(fake);
        Facade.Swap<IQueue>(fake.Queue);
        return fake;
    }

    internal static Task DispatchChain(PendingChain chain) => Dispatcher.Chain(chain);
    internal static Task<Batch> DispatchBatch(PendingBatch batch) => Dispatcher.Batch(batch);
}

public interface IBus
{
    Task Chain(PendingChain chain);
    Task<Batch> Batch(PendingBatch batch);
}

public sealed class PendingChain
{
    internal PendingChain(Job[] jobs) => Jobs = jobs;

    public IReadOnlyList<Job> Jobs { get; }
    internal string? Queue { get; private set; }
    internal string? Connection { get; private set; }
    internal TimeSpan? Delay { get; private set; }
    internal Job? CatchJob { get; private set; }

    public PendingChain OnQueue(string name) { Queue = name; return this; }
    public PendingChain OnConnection(string name) { Connection = name; return this; }
    public PendingChain DelayFirst(TimeSpan delay) { Delay = delay; return this; }

    /// <summary>A job to dispatch when a job of the chain fails for good.</summary>
    public PendingChain Catch(Job job) { CatchJob = job; return this; }

    public TaskAwaiter GetAwaiter() => Dispatch().GetAwaiter();
    public Task Dispatch() => Bus.DispatchChain(this);
}

public sealed class PendingBatch
{
    internal PendingBatch(Job[] jobs) => Jobs = [.. jobs];

    public List<Job> Jobs { get; }
    public string Name { get; private set; } = "";
    internal string? Queue { get; private set; }
    internal string? Connection { get; private set; }
    internal bool FailuresAllowed { get; private set; }
    internal Job? ThenJob { get; private set; }
    internal Job? CatchJob { get; private set; }
    internal Job? FinallyJob { get; private set; }

    public PendingBatch Named(string name) { Name = name; return this; }
    public PendingBatch OnQueue(string name) { Queue = name; return this; }
    public PendingBatch OnConnection(string name) { Connection = name; return this; }

    /// <summary>Keep the batch going when a job fails (by default the first failure cancels it).</summary>
    public PendingBatch AllowFailures(bool allow = true) { FailuresAllowed = allow; return this; }

    /// <summary>Dispatched when every job succeeded.</summary>
    public PendingBatch Then(Job job) { ThenJob = job; return this; }
    /// <summary>Dispatched on the first job failure.</summary>
    public PendingBatch Catch(Job job) { CatchJob = job; return this; }
    /// <summary>Dispatched when every job has run, whether or not some failed.</summary>
    public PendingBatch Finally(Job job) { FinallyJob = job; return this; }

    public TaskAwaiter<Batch> GetAwaiter() => Dispatch().GetAwaiter();
    public Task<Batch> Dispatch() => Bus.DispatchBatch(this);
}

/// <summary>A batch's state, read from the <c>job_batches</c> table.</summary>
public sealed class Batch
{
    public required string Id { get; init; }
    public string Name { get; init; } = "";
    public int TotalJobs { get; init; }
    public int PendingJobs { get; init; }
    public int FailedJobs { get; init; }
    public List<string> FailedJobIds { get; init; } = [];
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? CancelledAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }

    /// <summary>Jobs that have run successfully.</summary>
    public int ProcessedJobs => TotalJobs - PendingJobs;
    /// <summary>Percentage of jobs processed (0-100).</summary>
    public int Progress => TotalJobs == 0 ? 0 : ProcessedJobs * 100 / TotalJobs;
    public bool Finished => FinishedAt is not null;
    public bool Cancelled => CancelledAt is not null;
    public bool HasFailures => FailedJobs > 0;

    public Task Cancel() => Facade.Resolve<BatchRepository>().Cancel(Id);

    /// <summary>Add more jobs to a batch that has not finished.</summary>
    public Task Add(params Job[] jobs) => Facade.Resolve<BatchRepository>().Add(Id, jobs);

    /// <summary>The batch as it is now.</summary>
    public async Task<Batch> Fresh() => (await Bus.FindBatch(Id))!;
}

internal sealed class BusDispatcher(QueueManager queue, BatchRepository batches) : IBus
{
    public async Task Chain(PendingChain chain)
    {
        if (chain.Jobs.Count == 0) return;
        var first = chain.Jobs[0];
        first.Meta.Chain = [.. chain.Jobs.Skip(1).Select(job => JobSerializer.Serialize(job))];
        first.Meta.ChainQueue = chain.Queue;
        first.Meta.ChainConnection = chain.Connection;
        first.Meta.ChainCatch = chain.CatchJob is null ? null : JobSerializer.Serialize(chain.CatchJob);
        await queue.Push(first, chain.Queue, chain.Delay, chain.Connection);
    }

    public Task<Batch> Batch(PendingBatch batch) => batches.Create(batch);
}

/// <summary>Runs a job with its middleware, and does the bookkeeping afterwards (chain, batch, unique lock).</summary>
internal static class JobRunner
{
    public static async Task Execute(Job job)
    {
        if (job.Meta.Locale is { } locale) Lang.SetLocale(locale);
        if (job is IShouldBeUniqueUntilProcessing) await ReleaseUniqueLock(job);

        Func<Task> pipeline = job.Handle;
        foreach (var middleware in job.Middleware().Reverse())
        {
            var next = pipeline;
            pipeline = () => middleware.Handle(job, next);
        }
        await pipeline();
    }

    public static async Task Succeeded(Job job)
    {
        await ReleaseUniqueLock(job);
        if (job.Meta.BatchId is { } batch && !job.Meta.BatchCallback) await Facade.Resolve<BatchRepository>().JobSucceeded(batch);
        if (job.Meta.Chain is [var next, .. var rest])
        {
            var envelope = JobSerializer.Read(next);
            var meta = envelope.Meta ?? new();
            meta.Chain = rest;
            meta.ChainQueue = job.Meta.ChainQueue;
            meta.ChainConnection = job.Meta.ChainConnection;
            meta.ChainCatch = job.Meta.ChainCatch;
            var payload = JsonSerializer.Serialize(envelope with { Meta = meta }, JobSerializer.Options);
            var route = Type.GetType(envelope.Job) is { } type ? ((QueueManager)ServiceScope.Current.GetRequiredService<IQueue>()).Route(type) : default;
            await PushPayload(payload, job.Meta.ChainQueue ?? route.Queue, job.Meta.ChainConnection ?? route.Connection);
        }
    }

    public static async Task FailedForGood(Job job, string uuid, Exception exception)
    {
        await ReleaseUniqueLock(job);
        if (job.Meta.BatchId is { } batch && !job.Meta.BatchCallback) await Facade.Resolve<BatchRepository>().JobFailed(batch, uuid);
        if (job.Meta.ChainCatch is { } catchJob) await PushPayload(catchJob, job.Meta.ChainQueue, job.Meta.ChainConnection);
    }

    static Task PushPayload(string payload, string? queue, string? connection)
    {
        var manager = (QueueManager)ServiceScope.Current.GetRequiredService<IQueue>();
        return manager.PushPayload(payload, connection, queue ?? manager.DefaultQueue(connection), null);
    }

    public static async Task<bool> AcquireUniqueLock(Job job)
    {
        var key = $"unique-job:{job.GetType().FullName}:{job.UniqueId}";
        var lockHandle = Cache.Lock(key, TimeSpan.FromSeconds(Math.Max(1, job.UniqueFor)));
        if (!await lockHandle.Get()) return false;
        job.Meta.UniqueKey = key;
        job.Meta.UniqueOwner = lockHandle.Owner;
        return true;
    }

    static async Task ReleaseUniqueLock(Job job)
    {
        if (job.Meta is not { UniqueKey: { } key, UniqueOwner: { } owner }) return;
        await Cache.Lock(key, TimeSpan.FromSeconds(1), owner).Release();
        job.Meta.UniqueKey = null;
    }
}

/// <summary>The job_batches table (default database connection).</summary>
internal sealed class BatchRepository(QueueManager queue)
{
    static long Now => Date.UtcNow.ToUnixTimeSeconds();
    static TableQuery Table => DB.Connection().OnWriteConnection().Table("job_batches");

    sealed record Options(string? Then, string? Catch, string? Finally, bool AllowFailures, string? Queue, string? Connection);

    public async Task<Batch> Create(PendingBatch pending)
    {
        var id = Guid.NewGuid().ToString();
        var options = new Options(Serialize(pending.ThenJob), Serialize(pending.CatchJob), Serialize(pending.FinallyJob),
            pending.FailuresAllowed, pending.Queue, pending.Connection);
        await Table.Insert(new
        {
            id, name = pending.Name, total_jobs = pending.Jobs.Count, pending_jobs = pending.Jobs.Count, failed_jobs = 0,
            failed_job_ids = "[]", options = JsonSerializer.Serialize(options), cancelled_at = (long?)null, created_at = Now, finished_at = (long?)null,
        });
        foreach (var job in pending.Jobs)
        {
            job.Meta.BatchId = id;
            await queue.Push(job, pending.Queue, null, pending.Connection);
        }
        if (pending.Jobs.Count == 0) await TryFinish(id);
        return (await Find(id))!;
    }

    public async Task Add(string id, Job[] jobs)
    {
        var batch = await Find(id) ?? throw new InvalidOperationException($"Batch {id} does not exist.");
        if (batch.Finished) throw new InvalidOperationException($"Batch {id} has already finished.");
        var connection = DB.Connection();
        var total = connection.Quote("total_jobs");
        var pending = connection.Quote("pending_jobs");
        await connection.Statement($"UPDATE {connection.Quote("job_batches")} SET {total} = {total} + {{0}}, {pending} = {pending} + {{0}} WHERE {connection.Quote("id")} = {{1}}", jobs.Length, id);
        var options = await ReadOptions(id);
        foreach (var job in jobs)
        {
            job.Meta.BatchId = id;
            await queue.Push(job, options.Queue, null, options.Connection);
        }
    }

    public async Task<Batch?> Find(string id)
    {
        var row = await Table.Where("id", id).First();
        if (row is null) return null;
        static DateTimeOffset? Time(object? v) => v is null ? null : DateTimeOffset.FromUnixTimeSeconds(Convert.ToInt64(v));
        return new Batch
        {
            Id = id,
            Name = row["name"]?.ToString() ?? "",
            TotalJobs = Convert.ToInt32(row["total_jobs"]),
            PendingJobs = Convert.ToInt32(row["pending_jobs"]),
            FailedJobs = Convert.ToInt32(row["failed_jobs"]),
            FailedJobIds = JsonSerializer.Deserialize<List<string>>(row["failed_job_ids"]?.ToString() ?? "[]") ?? [],
            CreatedAt = Time(row["created_at"])!.Value,
            CancelledAt = Time(row["cancelled_at"]),
            FinishedAt = Time(row["finished_at"]),
        };
    }

    public Task Cancel(string id) => Table.Where("id", id).WhereNull("cancelled_at").Update(new { cancelled_at = Now });

    public async Task JobSucceeded(string id)
    {
        await Table.Where("id", id).Decrement("pending_jobs");
        await TryFinish(id);
    }

    public async Task JobFailed(string id, string uuid)
    {
        // Optimistic update: the failed id list is replaced only if nobody changed it meanwhile, so exactly one
        // worker sees the empty list and dispatches the catch job.
        bool first;
        while (true)
        {
            var current = (await Table.Where("id", id).Value("failed_job_ids"))?.ToString() ?? "[]";
            var ids = JsonSerializer.Deserialize<List<string>>(current) ?? [];
            first = ids.Count == 0;
            ids.Add(uuid);
            var updated = await Table.Where("id", id).WhereText("failed_job_ids", current)
                .Update(new { failed_job_ids = JsonSerializer.Serialize(ids) });
            if (updated == 1) break;
        }
        await Table.Where("id", id).Increment("failed_jobs");

        var options = await ReadOptions(id);
        if (!options.AllowFailures) await Cancel(id);
        if (first && options.Catch is { } catchJob) await Push(catchJob, id, options);
        await TryFinish(id);
    }

    // Exactly one worker wins the conditional update when the last job has run, and dispatches the callbacks.
    async Task TryFinish(string id)
    {
        var claimed = await Table.Where("id", id).WhereNull("finished_at").WhereColumn("pending_jobs", "=", "failed_jobs")
            .Update(new { finished_at = Now });
        if (claimed != 1) return;
        var batch = (await Find(id))!;
        var options = await ReadOptions(id);
        if (batch.FailedJobs == 0 && options.Then is { } then) await Push(then, id, options);
        if (options.Finally is { } final) await Push(final, id, options);
    }

    async Task<Options> ReadOptions(string id) =>
        JsonSerializer.Deserialize<Options>((await Table.Where("id", id).Value("options"))?.ToString() ?? "{}")!;

    Task Push(string payload, string id, Options options)
    {
        var envelope = JobSerializer.Read(payload);
        var meta = envelope.Meta ?? new();
        meta.BatchId = id;
        meta.BatchCallback = true;
        return queue.PushPayload(JsonSerializer.Serialize(envelope with { Meta = meta }, JobSerializer.Options), options.Connection,
            options.Queue ?? queue.DefaultQueue(options.Connection), null);
    }

    static string? Serialize(Job? job) => job is null ? null : JobSerializer.Serialize(job);
}

/// <summary>Records chains, batches, and pushed jobs; nothing runs.</summary>
public sealed class BusFake : IBus
{
    readonly List<PendingChain> chains = [];
    readonly List<PendingBatch> batches = [];

    /// <summary>Jobs dispatched on their own (the queue is faked too).</summary>
    public QueueFake Queue { get; } = new();

    public IReadOnlyList<PendingChain> Chains { get { lock (chains) return [.. chains]; } }
    public IReadOnlyList<PendingBatch> Batches { get { lock (batches) return [.. batches]; } }

    Task IBus.Chain(PendingChain chain)
    {
        lock (chains) chains.Add(chain);
        return Task.CompletedTask;
    }

    Task<Batch> IBus.Batch(PendingBatch batch)
    {
        lock (batches) batches.Add(batch);
        return Task.FromResult(new Batch { Id = Guid.NewGuid().ToString(), Name = batch.Name, TotalJobs = batch.Jobs.Count, PendingJobs = batch.Jobs.Count, CreatedAt = Date.UtcNow });
    }

    /// <summary>A chain of exactly these job types, in order, was dispatched.</summary>
    public void AssertChained(params Type[] jobs)
    {
        if (!Chains.Any(c => c.Jobs.Select(j => j.GetType()).SequenceEqual(jobs)))
            throw new InvalidOperationException($"No chain of [{string.Join(", ", jobs.Select(j => j.Name))}] was dispatched.");
    }

    public void AssertBatched(Func<PendingBatch, bool> predicate)
    {
        if (!Batches.Any(predicate)) throw new InvalidOperationException("No matching batch was dispatched.");
    }

    public void AssertBatchCount(int count)
    {
        if (Batches.Count != count) throw new InvalidOperationException($"Expected {count} batches, but {Batches.Count} were dispatched.");
    }

    public void AssertNothingBatched() => AssertBatchCount(0);

    public void AssertDispatched<TJob>(Func<TJob, bool>? predicate = null) where TJob : Job => Queue.AssertPushed(predicate);
    public void AssertNotDispatched<TJob>(Func<TJob, bool>? predicate = null) where TJob : Job => Queue.AssertNotPushed(predicate);
}
