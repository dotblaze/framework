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

/// <summary>Picks the driver from config/queue.json: { "default": "database", "connections": { ... } }.</summary>
internal sealed class QueueManager(IConfiguration config, DatabaseManager db) : IQueue
{
    public string DefaultConnection => config["queue:default"] ?? "sync";

    public Task Push(Job job, string? queue = null, TimeSpan? delay = null, string? connection = null) =>
        Driver(connection).Push(JobSerializer.Serialize(job), queue ?? DefaultQueue(connection), delay);

    public string DefaultQueue(string? connection) =>
        config[$"queue:connections:{connection ?? DefaultConnection}:queue"] ?? "default";

    public IQueueDriver Driver(string? connection = null)
    {
        connection ??= DefaultConnection;
        var section = config.GetSection($"queue:connections:{connection}");
        var driver = section["driver"] ?? connection;
        return driver switch
        {
            "sync" => new SyncQueue(),
            "database" => Database(connection),
            _ => throw new InvalidOperationException($"Unknown queue driver '{driver}' (options: sync, database)."),
        };
    }

    public DatabaseQueue Database(string? connection = null)
    {
        var name = connection ?? DefaultConnection;
        var section = config.GetSection($"queue:connections:{name}");
        var driver = section["driver"] ?? name;
        if (driver != "database")
            throw new InvalidOperationException(
                $"Queue connection '{name}' uses the '{driver}' driver. Only 'database' connections can be worked: " +
                "sync jobs already run when they are dispatched. Set queue.default or --connection to a database connection.");
        return new DatabaseQueue(db.Context(section["connection"]), name, section.GetValue("retry_after", 90), db.Context());
    }

    /// <summary>The failed_jobs table is always on the default database connection, whatever the queue's own database.</summary>
    public DatabaseQueue Failed() => new(db.Context(), DefaultConnection, 90, db.Context());

    /// <summary>Push failed jobs (null id = all) back onto the queue connection they failed on. Returns the number of jobs.</summary>
    public async Task<int> Retry(long? id)
    {
        var failed = Failed();
        var jobs = (await failed.FailedJobs()).Where(f => id is null || f.Id == id).ToList();
        foreach (var job in jobs)
        {
            var connection = config.GetSection($"queue:connections:{job.Connection}").Exists() ? job.Connection : null;
            await Database(connection).Push(job.Payload, job.Queue, null);
            await failed.DeleteFailed(job.Id);
        }
        return jobs.Count;
    }
}

internal interface IQueueDriver
{
    Task Push(string payload, string queue, TimeSpan? delay);
}

internal sealed class SyncQueue : IQueueDriver
{
    // Goes through serialization too, so payload errors show up during development.
    public async Task Push(string payload, string queue, TimeSpan? delay)
    {
        var job = JobSerializer.Restore(JobSerializer.Read(payload), attempts: 1);
        try { await job.Handle(); }
        catch (Exception e)
        {
            await job.Failed(e);
            throw;
        }
    }
}

/// <summary>
/// Database driver. Jobs are claimed with a conditional UPDATE (not SELECT ... FOR UPDATE),
/// so it is safe for many workers on every provider, including SQLite.
/// </summary>
internal sealed class DatabaseQueue(DotBlazeDbContext db, string connection, int retryAfterSeconds, DotBlazeDbContext failedDb) : IQueueDriver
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

    public async Task<JobRecord?> Pop(string queue)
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
            if (claimed == 1) return await db.Set<JobRecord>().AsNoTracking().FirstAsync(j => j.Id == id);
        }
        return null;
    }

    public Task Delete(long id) => db.Set<JobRecord>().Where(j => j.Id == id).ExecuteDeleteAsync();

    public Task Release(long id, int delaySeconds)
    {
        var available = Now + delaySeconds;
        return db.Set<JobRecord>().Where(j => j.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.ReservedAt, (long?)null).SetProperty(j => j.AvailableAt, available));
    }

    public async Task Fail(JobRecord job, string uuid, Exception exception)
    {
        var now = DateTime.UtcNow;
        var text = exception.ToString();
        await failedDb.Database.ExecuteSqlAsync(
            $"INSERT INTO failed_jobs (uuid, connection, queue, payload, exception, failed_at) VALUES ({uuid}, {connection}, {job.Queue}, {job.Payload}, {text}, {now})");
    }

    public Task<List<FailedJobRecord>> FailedJobs() => failedDb.Set<FailedJobRecord>().AsNoTracking().OrderBy(f => f.Id).ToListAsync();

    public Task<int> DeleteFailed(long id) => failedDb.Set<FailedJobRecord>().Where(f => f.Id == id).ExecuteDeleteAsync();

    public Task<int> Flush() => failedDb.Set<FailedJobRecord>().ExecuteDeleteAsync();
}

/// <summary>Queue worker: used by `queue:work` and optionally runs alongside the web app (config queue.worker = true).</summary>
public sealed class Worker(IServiceProvider root, ILogger<Worker> log, AppAssembly app, IConfiguration config)
{
    /// <summary>How long a timed-out job gets to react to its cancelled token before the worker gives up on it.</summary>
    public TimeSpan TimeoutGrace { get; set; } = TimeSpan.FromSeconds(10);

    // Replaceable so tests can observe the exit without ending the test process.
    internal Action<int> Exit { get; set; } = Environment.Exit;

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
            var driver = ((QueueManager)ServiceScope.Current.GetRequiredService<IQueue>()).Database(connection);
            var record = await driver.Pop(queue);
            if (record is null) return;
            processed = true;
            await Process(driver, record, exitOnStuckJob, stop);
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

    async Task Process(DatabaseQueue driver, JobRecord record, bool exitOnStuckJob, CancellationToken stop)
    {
        JobSerializer.Envelope? envelope = null;
        Job? job = null;
        var stuck = false;
        try
        {
            envelope = JobSerializer.Read(record.Payload);
            job = JobSerializer.Restore(envelope, record.Attempts);
            log.LogInformation("Processing {Job} #{Id} (attempt {Attempt})", envelope.DisplayName, record.Id, record.Attempts);

            // Not linked to the worker's stop token: Ctrl+C lets the current job finish, like Laravel.
            using var cancellation = new CancellationTokenSource();
            if (job.Timeout is { } timeout) cancellation.CancelAfter(timeout);
            job.Cancellation = cancellation.Token;
            Job.SetCurrentCancellation(cancellation.Token);

            var handle = job.Handle();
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
            await driver.Delete(record.Id);
        }
        catch (Exception e)
        {
            // In-app worker: the stuck job keeps running here, so it must not be retried (it would run twice at once).
            await HandleFailure(driver, record, envelope, job, e, retry: !(stuck && !exitOnStuckJob));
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

    async Task HandleFailure(DatabaseQueue driver, JobRecord record, JobSerializer.Envelope? envelope, Job? job, Exception e, bool retry)
    {
        var maxTries = envelope?.MaxTries ?? 1;
        if (retry && record.Attempts < maxTries)
        {
            var backoff = envelope!.Backoff[Math.Min(record.Attempts - 1, envelope.Backoff.Length - 1)];
            log.LogWarning(e, "Job #{Id} failed, retrying in {Delay} seconds", record.Id, backoff);
            await driver.Release(record.Id, backoff);
            return;
        }

        log.LogError(e, "Job #{Id} failed permanently after {Attempts} attempts", record.Id, record.Attempts);
        await driver.Fail(record, envelope?.Uuid ?? Guid.NewGuid().ToString(), e);
        await driver.Delete(record.Id);
        if (job is not null)
        {
            try { await job.Failed(e); }
            catch (Exception callback) { log.LogError(callback, "Failed() on job #{Id} threw an exception", record.Id); }
        }
    }
}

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
