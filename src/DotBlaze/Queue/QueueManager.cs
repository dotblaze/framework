using System.ComponentModel.DataAnnotations.Schema;

namespace DotBlaze;

[Table("jobs")]
public sealed class JobRecord
{
    public long Id { get; set; }
    public string Queue { get; set; } = "";
    public string Payload { get; set; } = "";
    public int Attempts { get; set; }
    public long? ReservedAt { get; set; }
    public long AvailableAt { get; set; }
    public long CreatedAt { get; set; }
}

[Table("failed_jobs")]
public sealed class FailedJobRecord
{
    public long Id { get; set; }
    public string Uuid { get; set; } = "";
    public string Connection { get; set; } = "";
    public string Queue { get; set; } = "";
    public string Payload { get; set; } = "";
    public string Exception { get; set; } = "";
    public DateTime FailedAt { get; set; }
}

/// <summary>A job taken from a queue by a worker. <see cref="Id"/> and <see cref="Reservation"/> are driver data.</summary>
public sealed record ReservedJob(string Id, string Queue, string Payload, int Attempts)
{
    public object? Reservation { get; init; }
}

/// <summary>A queue driver. Built in: sync, database; others come from packages (e.g. redis from DotBlaze.Redis).</summary>
public interface IQueueDriver
{
    Task Push(string payload, string queue, TimeSpan? delay);
}

/// <summary>A queue a worker can take jobs from. <see cref="Pop"/> must reserve the job atomically, so no two workers get it.</summary>
public interface IWorkableQueue : IQueueDriver
{
    /// <summary>Reserve the next available job (or one whose reservation is older than retry_after), counting the attempt.</summary>
    Task<ReservedJob?> Pop(string queue);
    Task Delete(ReservedJob job);
    /// <summary>Put the job back to be retried after <paramref name="delaySeconds"/>.</summary>
    Task Release(ReservedJob job, int delaySeconds);
    /// <summary>Jobs waiting in the queue (including delayed and reserved ones), for monitoring.</summary>
    Task<long> Size(string queue);
}

/// <summary>Creates a queue driver for a connection; register it with <c>services.AddKeyedSingleton&lt;IQueueConnector, T&gt;("driver")</c>.</summary>
public interface IQueueConnector
{
    IWorkableQueue Connect(string connection, IConfigurationSection config);
}

/// <summary>Picks the driver from config/queue.json: { "default": "database", "connections": { ... } }.</summary>
internal sealed class QueueManager(IConfiguration config, DatabaseManager db, IServiceProvider services) : IQueue
{
    public string DefaultConnection => config["queue:default"] ?? "sync";

    public Task Push(Job job, string? queue = null, TimeSpan? delay = null, string? connection = null)
    {
        async Task Send()
        {
            // A unique job that is already waiting or running is not pushed again.
            if (job is IShouldBeUnique && job.Meta.UniqueKey is null && !await JobRunner.AcquireUniqueLock(job)) return;
            job.Meta.Locale ??= Lang.Locale;
            await Driver(connection).Push(JobSerializer.Serialize(job), queue ?? DefaultQueue(connection), delay);
        }

        var afterCommit = job.Meta.AfterCommit ?? (job.AfterCommit || config.GetValue($"queue:connections:{connection ?? DefaultConnection}:after_commit", false));
        return afterCommit ? DB.AfterCommit(Send) : Send();
    }

    public string DefaultQueue(string? connection) =>
        config[$"queue:connections:{connection ?? DefaultConnection}:queue"] ?? "default";

    public IQueueDriver Driver(string? connection = null)
    {
        connection ??= DefaultConnection;
        var driver = config[$"queue:connections:{connection}:driver"] ?? connection;
        return driver == "sync" ? new SyncQueue() : Workable(connection);
    }

    /// <summary>The driver of a connection that workers can take jobs from (every driver except sync).</summary>
    public IWorkableQueue Workable(string? connection = null)
    {
        var name = connection ?? DefaultConnection;
        var section = config.GetSection($"queue:connections:{name}");
        var driver = section["driver"] ?? name;
        return driver switch
        {
            "sync" => throw new InvalidOperationException(
                $"Queue connection '{name}' uses the 'sync' driver: its jobs already run when they are dispatched. " +
                "Set queue.default or --connection to a database or redis connection."),
            "database" => new DatabaseQueue(db.Context(section["connection"]), section.GetValue("retry_after", 90)),
            _ => services.GetKeyedService<IQueueConnector>(driver)?.Connect(name, section)
                 ?? throw new InvalidOperationException(driver == "redis"
                     ? "The redis queue driver requires package DotBlaze.Redis. Run: dotnet add package DotBlaze.Redis"
                     : $"Unknown queue driver '{driver}' (options: sync, database, redis)."),
        };
    }

    /// <summary>The failed_jobs table is always on the default database connection, whatever the queue's driver.</summary>
    public FailedJobStore Failed() => new(db.Context());

    /// <summary>Push failed jobs (null id = all) back onto the queue connection they failed on. Returns the number of jobs.</summary>
    public async Task<int> Retry(long? id)
    {
        var failed = Failed();
        var jobs = (await failed.FailedJobs()).Where(f => id is null || f.Id == id).ToList();
        foreach (var job in jobs)
        {
            var connection = config.GetSection($"queue:connections:{job.Connection}").Exists() ? job.Connection : null;
            await Workable(connection).Push(job.Payload, job.Queue, null);
            await failed.DeleteFailed(job.Id);
        }
        return jobs.Count;
    }
}

internal sealed class SyncQueue : IQueueDriver
{
    // Goes through serialization too, so payload errors show up during development.
    public async Task Push(string payload, string queue, TimeSpan? delay)
    {
        var envelope = JobSerializer.Read(payload);
        var job = JobSerializer.Restore(envelope, attempts: 1);
        try
        {
            await JobRunner.Execute(job);
            await JobRunner.Succeeded(job);
        }
        catch (JobReleasedException) { }   // there is no queue to put it back on
        catch (Exception e)
        {
            await job.Failed(e);
            await JobRunner.FailedForGood(job, envelope.Uuid, e);
            // A failing batch job is recorded in its batch; the batch's other jobs still run.
            if (job.Meta.BatchId is null || job.Meta.BatchCallback) throw;
        }
    }
}

/// <summary>
/// Database driver. Jobs are claimed with a conditional UPDATE (not SELECT ... FOR UPDATE),
/// so it is safe for many workers on every provider, including SQLite.
/// </summary>
internal sealed class DatabaseQueue(DotBlazeDbContext db, int retryAfterSeconds) : IWorkableQueue
{
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public async Task Push(string payload, string queue, TimeSpan? delay)
    {
        var now = Now;
        var available = now + (long)(delay?.TotalSeconds ?? 0);
        // Direct SQL, not SaveChanges: other unsaved model changes are not saved along with it.
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO jobs (queue, payload, attempts, reserved_at, available_at, created_at) VALUES ({queue}, {payload}, 0, NULL, {available}, {now})");
    }

    public async Task<ReservedJob?> Pop(string queue)
    {
        var now = Now;
        var expired = now - retryAfterSeconds;
        var candidates = await db.Set<JobRecord>().AsNoTracking()
            .Where(j => j.Queue == queue && ((j.ReservedAt == null && j.AvailableAt <= now) || j.ReservedAt <= expired))
            .OrderBy(j => j.Id).Select(j => j.Id).Take(5).ToListAsync();

        foreach (var id in candidates)
        {
            var claimed = await db.Set<JobRecord>()
                .Where(j => j.Id == id && ((j.ReservedAt == null && j.AvailableAt <= now) || j.ReservedAt <= expired))
                .ExecuteUpdateAsync(s => s.SetProperty(j => j.ReservedAt, now).SetProperty(j => j.Attempts, j => j.Attempts + 1));
            if (claimed == 1)
            {
                var record = await db.Set<JobRecord>().AsNoTracking().FirstAsync(j => j.Id == id);
                return new ReservedJob(record.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), record.Queue, record.Payload, record.Attempts);
            }
        }
        return null;
    }

    public Task Delete(ReservedJob job)
    {
        var id = long.Parse(job.Id, System.Globalization.CultureInfo.InvariantCulture);
        return db.Set<JobRecord>().Where(j => j.Id == id).ExecuteDeleteAsync();
    }

    public Task Release(ReservedJob job, int delaySeconds)
    {
        var id = long.Parse(job.Id, System.Globalization.CultureInfo.InvariantCulture);
        var available = Now + delaySeconds;
        return db.Set<JobRecord>().Where(j => j.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.ReservedAt, (long?)null).SetProperty(j => j.AvailableAt, available));
    }

    public async Task<long> Size(string queue) => await db.Set<JobRecord>().LongCountAsync(j => j.Queue == queue);
}

/// <summary>The failed_jobs table, on the default database connection for every queue driver.</summary>
internal sealed class FailedJobStore(DotBlazeDbContext db)
{
    public async Task Add(string connection, ReservedJob job, string uuid, Exception exception)
    {
        var now = DateTime.UtcNow;
        var text = exception.ToString();
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO failed_jobs (uuid, connection, queue, payload, exception, failed_at) VALUES ({uuid}, {connection}, {job.Queue}, {job.Payload}, {text}, {now})");
    }

    public Task<List<FailedJobRecord>> FailedJobs() => db.Set<FailedJobRecord>().AsNoTracking().OrderBy(f => f.Id).ToListAsync();

    public Task<int> DeleteFailed(long id) => db.Set<FailedJobRecord>().Where(f => f.Id == id).ExecuteDeleteAsync();

    public Task<int> Flush() => db.Set<FailedJobRecord>().ExecuteDeleteAsync();
}

/// <summary>Queue worker: used by `queue:work` and optionally runs alongside the web app (config queue.worker = true).</summary>
public sealed class Worker(IServiceProvider root, ILogger<Worker> log, AppAssembly app, IConfiguration config)
{
    /// <summary>How long a timed-out job gets to react to its cancelled token before the worker gives up on it.</summary>
    public TimeSpan TimeoutGrace { get; set; } = TimeSpan.FromSeconds(10);

    // Replaceable so tests can observe the exit without ending the test process.
    internal Action<int> Exit { get; set; } = Environment.Exit;

    /// <summary>Process jobs from <paramref name="queues"/> (in priority order) until <paramref name="stop"/> fires.</summary>
    /// <param name="queues">Queue names, highest priority first.</param>
    /// <param name="connection">The queue connection; null for <c>queue.default</c>.</param>
    /// <param name="sleep">How long to wait when every queue is empty.</param>
    /// <param name="stop">Stops the worker after the current job.</param>
    /// <param name="stopWhenEmpty">Return once the queues are empty (<c>queue:work --stop-when-empty</c>).</param>
    /// <param name="exitOnStuckJob">
    /// True for `queue:work`: when a job ignores its timeout, mark it failed and end the process so a supervisor
    /// restarts a clean worker. False for the in-app worker, which cannot exit: it logs and moves on while the stuck job keeps running.
    /// </param>
    public async Task Run(string[] queues, string? connection, TimeSpan sleep, CancellationToken stop, bool stopWhenEmpty = false, bool exitOnStuckJob = false)
    {
        EnsureTimeoutsFitRetryAfter(connection);
        while (!stop.IsCancellationRequested)
        {
            var processed = false;
            foreach (var queue in queues)
            {
                if (stop.IsCancellationRequested) break;
                processed = await RunNext(queue, connection, exitOnStuckJob, stop);
                if (processed) break;   // priority: the first queue is drained first
            }

            if (processed) continue;
            if (stopWhenEmpty) return;
            try { await Task.Delay(sleep, stop); } catch (OperationCanceledException) { }
        }
    }

    /// <summary>Process one job from the queue. False if the queue is empty.</summary>
    public async Task<bool> RunNext(string queue, string? connection = null, bool exitOnStuckJob = false, CancellationToken stop = default)
    {
        var processed = false;
        await ServiceScope.Run(root, async () =>
        {
            var manager = (QueueManager)ServiceScope.Current.GetRequiredService<IQueue>();
            var driver = manager.Workable(connection);
            var record = await driver.Pop(queue);
            if (record is null) return;
            processed = true;
            await Process(driver, connection ?? manager.DefaultConnection, record, exitOnStuckJob, stop);
        });
        return processed;
    }

    /// <summary>
    /// A job still running after retry_after is claimed again by another worker, so every Timeout must be shorter.
    /// </summary>
    internal void EnsureTimeoutsFitRetryAfter(string? connection)
    {
        var name = connection ?? config["queue:default"] ?? "sync";
        var retryAfter = TimeSpan.FromSeconds(config.GetValue($"queue:connections:{name}:retry_after", 90));
        var tooLong = app.Types(typeof(Job))
            .Where(t => t.GetConstructor(Type.EmptyTypes) is not null)
            .Select(t => (Type: t, Timeout: ((Job)Activator.CreateInstance(t)!).Timeout))
            .Where(x => x.Timeout is { } timeout && timeout + TimeoutGrace >= retryAfter)
            .ToList();
        if (tooLong.Count > 0)
            throw new InvalidOperationException(
                $"Job timeout (+{TimeoutGrace.TotalSeconds:0}s grace) must be shorter than retry_after ({retryAfter.TotalSeconds:0}s) " +
                $"of queue connection '{name}', otherwise a running job is picked up twice: " +
                string.Join(", ", tooLong.Select(x => $"{x.Type.Name} ({x.Timeout!.Value.TotalSeconds:0}s)")) + ".");
    }

    async Task Process(IWorkableQueue driver, string connection, ReservedJob record, bool exitOnStuckJob, CancellationToken stop)
    {
        JobSerializer.Envelope? envelope = null;
        Job? job = null;
        var stuck = false;
        try
        {
            envelope = JobSerializer.Read(record.Payload);
            job = JobSerializer.Restore(envelope, record.Attempts);
            // Released too often, or its worker died on the last attempt: do not run it again.
            if (record.Attempts > envelope.MaxTries)
                throw new MaxAttemptsExceededException(envelope.DisplayName, envelope.MaxTries);
            log.LogInformation("Processing {Job} #{Id} (attempt {Attempt})", envelope.DisplayName, record.Id, record.Attempts);

            // Not linked to the worker's stop token: Ctrl+C lets the current job finish, like Laravel.
            using var cancellation = new CancellationTokenSource();
            if (job.Timeout is { } timeout) cancellation.CancelAfter(timeout);
            job.Cancellation = cancellation.Token;
            Job.SetCurrentCancellation(cancellation.Token);

            var handle = JobRunner.Execute(job);
            if (job.Timeout is { } limit && await Task.WhenAny(handle, Task.Delay(limit + TimeoutGrace)) != handle)
            {
                stuck = true;
                throw new JobTimeoutException(envelope.DisplayName, limit, ignoredCancellation: true);
            }
            try { await handle; }
            catch (OperationCanceledException) when (job.Timeout is { } t && cancellation.IsCancellationRequested)
            {
                throw new JobTimeoutException(envelope.DisplayName, t, ignoredCancellation: false);
            }
            await driver.Delete(record);
            await JobRunner.Succeeded(job);
        }
        catch (JobReleasedException released)
        {
            log.LogInformation("Job #{Id} released back onto the queue for {Delay} seconds", record.Id, released.DelaySeconds);
            await driver.Release(record, released.DelaySeconds);
        }
        catch (Exception e)
        {
            // In-app worker: the stuck job keeps running here, so it must not be retried (it would run twice at once).
            await HandleFailure(driver, connection, record, envelope, job, e, retry: !(stuck && !exitOnStuckJob));
        }

        if (stuck)
        {
            if (!exitOnStuckJob)
            {
                log.LogCritical("Job #{Id} ignored its timeout and is still running in the background", record.Id);
                return;
            }
            log.LogCritical("Job #{Id} ignored its timeout; stopping this worker so a fresh one can take over", record.Id);
            Exit(1);
        }
    }

    async Task HandleFailure(IWorkableQueue driver, string connection, ReservedJob record, JobSerializer.Envelope? envelope, Job? job, Exception e, bool retry)
    {
        var maxTries = envelope?.MaxTries ?? 1;
        if (retry && record.Attempts < maxTries && e is not MaxAttemptsExceededException)
        {
            var backoff = envelope!.Backoff[Math.Min(record.Attempts - 1, envelope.Backoff.Length - 1)];
            log.LogWarning(e, "Job #{Id} failed, retrying in {Delay} seconds", record.Id, backoff);
            await driver.Release(record, backoff);
            return;
        }

        log.LogError(e, "Job #{Id} failed permanently after {Attempts} attempts", record.Id, record.Attempts);
        var uuid = envelope?.Uuid ?? Guid.NewGuid().ToString();
        await ((QueueManager)ServiceScope.Current.GetRequiredService<IQueue>()).Failed().Add(connection, record, uuid, e);
        await driver.Delete(record);
        if (job is not null)
        {
            try { await job.Failed(e); }
            catch (Exception callback) { log.LogError(callback, "Failed() on job #{Id} threw an exception", record.Id); }
            await JobRunner.FailedForGood(job, uuid, e);
        }
    }
}

/// <summary>The job has been attempted more often than its <see cref="Job.Tries"/> (e.g. released too often).</summary>
public sealed class MaxAttemptsExceededException(string job, int tries) : Exception($"{job} has been attempted too many times (tries: {tries}).");

/// <summary>The job ran longer than its <see cref="Job.Timeout"/>.</summary>
public sealed class JobTimeoutException(string job, TimeSpan timeout, bool ignoredCancellation) : Exception(
    $"{job} exceeded its timeout of {timeout.TotalSeconds:0.###}s" +
    (ignoredCancellation ? " and ignored the cancellation token." : "."))
{
    public bool IgnoredCancellation => ignoredCancellation;
}

internal sealed class QueueWorkerService(Worker worker, IConfiguration config) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => worker.Run(
        (config["queue:worker_queues"] ?? "default").Split(','), null, TimeSpan.FromSeconds(3), stoppingToken, exitOnStuckJob: false);
}
