using System.ComponentModel.DataAnnotations.Schema;

namespace Rakit;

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
        var section = config.GetSection($"queue:connections:{connection ?? DefaultConnection}");
        return new DatabaseQueue(db.Context(section["connection"]), connection ?? DefaultConnection,
            section.GetValue("retry_after", 90));
    }

    /// <summary>The failed_jobs table is on the default database connection.</summary>
    public DatabaseQueue Failed() => new(db.Context(), "database", 90);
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
internal sealed class DatabaseQueue(RakitDbContext db, string connection, int retryAfterSeconds) : IQueueDriver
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
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO failed_jobs (uuid, connection, queue, payload, exception, failed_at) VALUES ({uuid}, {connection}, {job.Queue}, {job.Payload}, {text}, {now})");
    }

    public Task<List<FailedJobRecord>> FailedJobs() => db.Set<FailedJobRecord>().AsNoTracking().OrderBy(f => f.Id).ToListAsync();

    /// <summary>Return failed jobs to the queue (null id = all). Returns the number of jobs.</summary>
    public async Task<int> Retry(long? id)
    {
        var failed = await db.Set<FailedJobRecord>().AsNoTracking().Where(f => id == null || f.Id == id).ToListAsync();
        foreach (var f in failed)
        {
            await Push(f.Payload, f.Queue, null);
            await db.Set<FailedJobRecord>().Where(x => x.Id == f.Id).ExecuteDeleteAsync();
        }
        return failed.Count;
    }

    public Task<int> Flush() => db.Set<FailedJobRecord>().ExecuteDeleteAsync();
}

/// <summary>Queue worker: used by `queue:work` and optionally runs alongside the web app (config queue.worker = true).</summary>
public sealed class Worker(IServiceProvider root, ILogger<Worker> log)
{
    public async Task Run(string[] queues, string? connection, TimeSpan sleep, CancellationToken stop, bool stopWhenEmpty = false)
    {
        while (!stop.IsCancellationRequested)
        {
            var processed = false;
            foreach (var queue in queues)
            {
                if (stop.IsCancellationRequested) break;
                processed = await RunNext(queue, connection);
                if (processed) break;   // priority: the first queue is drained first
            }

            if (processed) continue;
            if (stopWhenEmpty) return;
            try { await Task.Delay(sleep, stop); } catch (OperationCanceledException) { }
        }
    }

    /// <summary>Process one job from the queue. False if the queue is empty.</summary>
    public async Task<bool> RunNext(string queue, string? connection = null)
    {
        var processed = false;
        await ServiceScope.Run(root, async () =>
        {
            var driver = ((QueueManager)ServiceScope.Current.GetRequiredService<IQueue>()).Database(connection);
            var record = await driver.Pop(queue);
            if (record is null) return;
            processed = true;
            await Process(driver, record);
        });
        return processed;
    }

    async Task Process(DatabaseQueue driver, JobRecord record)
    {
        JobSerializer.Envelope? envelope = null;
        Job? job = null;
        try
        {
            envelope = JobSerializer.Read(record.Payload);
            job = JobSerializer.Restore(envelope, record.Attempts);
            log.LogInformation("Processing {Job} #{Id} (attempt {Attempt})", envelope.DisplayName, record.Id, record.Attempts);
            await job.Handle();
            await driver.Delete(record.Id);
        }
        catch (Exception e)
        {
            var maxTries = envelope?.MaxTries ?? 1;
            if (record.Attempts < maxTries)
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
}

internal sealed class QueueWorkerService(Worker worker, IConfiguration config) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => worker.Run(
        (config["queue:worker_queues"] ?? "default").Split(','), null, TimeSpan.FromSeconds(3), stoppingToken);
}
