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
    /// <summary>Delete every job of the queue (including delayed and reserved ones). Returns how many there were.</summary>
    Task<long> Clear(string queue) => throw new NotSupportedException($"{GetType().Name} cannot clear a queue.");
}

/// <summary>Creates a queue driver for a connection; register it with <c>services.AddKeyedSingleton&lt;IQueueConnector, T&gt;("driver")</c>.</summary>
public interface IQueueConnector
{
    IWorkableQueue Connect(string connection, IConfigurationSection config);
}

/// <summary>Picks the driver from config/Queue.cs: <c>new { @default = "database", connections = new { ... } }</c>.</summary>
internal sealed class QueueManager(IConfiguration config, DatabaseManager db, IServiceProvider services, ILogger<QueueManager> log) : IQueue
{
    public string DefaultConnection => config["queue:default"] ?? "sync";

    public Task Push(Job job, string? queue = null, TimeSpan? delay = null, string? connection = null)
    {
        // Again after Queue.Push, for chains and batches, which come here directly.
        var route = Route(job.RoutedType);
        queue ??= route.Queue;
        connection ??= route.Connection;
        var metadata = Context.Snapshot();
        async Task Send()
        {
            // A unique job that is already waiting or running is not pushed again.
            if (job is IShouldBeUnique && job.Meta.UniqueKey is null && !await JobRunner.AcquireUniqueLock(job)) return;
            job.Meta.Locale ??= Lang.Locale;
            await PushPayload(JobSerializer.Serialize(job, metadata), connection, queue ?? DefaultQueue(connection), delay);
        }

        var afterCommit = job.Meta.AfterCommit ?? (job.AfterCommit || config.GetValue($"queue:connections:{connection ?? DefaultConnection}:after_commit", false));
        return afterCommit ? DB.AfterCommit(Send) : Send();
    }

    /// <summary>Push a serialized job and emit <see cref="JobQueued"/> (not for the sync driver, which runs it right away).</summary>
    internal async Task PushPayload(string payload, string? connection, string queue, TimeSpan? delay)
    {
        if (Failover(connection ?? DefaultConnection) is { } connections)
        {
            foreach (var candidate in connections[..^1])
            {
                try { await Driver(candidate).Push(payload, queue, delay); }
                // The sync driver runs the job: when that throws, the job failed, not the queue.
                catch (Exception e) when (e is not OperationCanceledException && !IsSync(candidate))
                {
                    var name = JobSerializer.Read(payload).DisplayName;
                    log.LogError(e, "{Job} could not be pushed to queue connection [{Connection}]; using the next one", name, candidate);
                    try { await Event.Dispatch(new QueueFailedOver(candidate, queue, name, e)); }
                    catch (Exception listener) { log.LogError(listener, "A QueueFailedOver listener threw an exception"); }
                    continue;
                }
                Queued(candidate);
                return;
            }
            connection = connections[^1];
        }
        await Driver(connection).Push(payload, queue, delay);
        Queued(connection ?? DefaultConnection);

        void Queued(string pushedTo)
        {
            if (IsSync(pushedTo)) return;
            Instrumentation.Emit(() =>
            {
                var envelope = JobSerializer.Read(payload);
                return new JobQueued(envelope.Uuid, envelope.DisplayName, pushedTo, queue, payload, delay);
            });
        }
    }

    bool IsSync(string connection) => (config[$"queue:connections:{connection}:driver"] ?? connection) == "sync";

    /// <summary>The connections of a "failover" connection, in order; null for any other driver.</summary>
    string[]? Failover(string connection)
    {
        var section = config.GetSection($"queue:connections:{connection}");
        if (section["driver"] != "failover") return null;
        var connections = section.GetSection("connections").Get<string[]>() ?? [];
        if (connections.Length == 0)
            throw new InvalidOperationException($"Queue connection '{connection}' uses the failover driver, so it needs a list of connections: connections = new[] {{ \"redis\", \"database\" }}.");
        if (connections.FirstOrDefault(c => c == connection || config[$"queue:connections:{c}:driver"] == "failover") is { } nested)
            throw new InvalidOperationException($"Queue connection '{connection}' cannot fail over to '{nested}', which is a failover connection too.");
        return connections;
    }

    internal (string? Queue, string? Connection) Route(Type type) => services.GetRequiredService<QueueRoutes>().For(type);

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
            "failover" => throw new InvalidOperationException(
                $"Queue connection '{name}' uses the 'failover' driver, which only dispatches jobs. Use its connections by name instead: " +
                $"{string.Join(", ", Failover(name)!)}."),
            "database" => new DatabaseQueue(db.Context(section["connection"]), section.GetValue("retry_after", 90)),
            _ => services.GetKeyedService<IQueueConnector>(driver)?.Connect(name, section)
                 ?? throw new InvalidOperationException(driver switch
                 {
                     "redis" => "The redis queue driver requires package DotBlaze.Redis. Run: dotnet add package DotBlaze.Redis",
                     "sqs" => "The sqs queue driver requires package DotBlaze.Aws. Run: dotnet add package DotBlaze.Aws",
                     _ => $"Unknown queue driver '{driver}' (options: sync, database, redis, sqs, failover).",
                 }),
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
            Workable(connection);   // a failed job is never retried on the sync driver
            await PushPayload(job.Payload, connection ?? DefaultConnection, job.Queue, null);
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
        using var context = Context.Scope(envelope.Meta?.Context);
        var job = JobSerializer.Restore(envelope, attempts: 1);
        Instrumentation.Emit(() => new JobProcessing(envelope.Uuid, envelope.DisplayName, "sync", queue, payload, 1));
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            await JobRunner.Execute(job);
            Instrumentation.Emit(() => new JobProcessed(envelope.Uuid, envelope.DisplayName, "sync", queue, payload, 1, System.Diagnostics.Stopwatch.GetElapsedTime(started)));
            await JobRunner.Succeeded(job);
        }
        catch (JobReleasedException) { }   // there is no queue to put it back on
        catch (Exception e)
        {
            Instrumentation.Emit(() => new JobFailed(envelope.Uuid, envelope.DisplayName, "sync", queue, payload, 1, System.Diagnostics.Stopwatch.GetElapsedTime(started), e));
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
    static long Now => Date.UtcNow.ToUnixTimeSeconds();

    public async Task Push(string payload, string queue, TimeSpan? delay)
    {
        var now = Now;
        var available = now + (long)(delay?.TotalSeconds ?? 0);
        // Direct SQL, not SaveChanges: other unsaved model changes are not saved along with it.
        await new DatabaseConnection(db).Table("jobs").Insert(new
        {
            queue, payload, attempts = 0, reserved_at = (long?)null, available_at = available, created_at = now,
        });
    }

    public async Task<ReservedJob?> Pop(string queue)
    {
        var now = Now;
        var expired = now - retryAfterSeconds;
        var candidates = await db.Set<JobRecord>().TagWith(ReadReplicaRouting.WriteTag).AsNoTracking()
            .Where(j => j.Queue == queue && ((j.ReservedAt == null && j.AvailableAt <= now) || j.ReservedAt <= expired))
            .OrderBy(j => j.Id).Select(j => j.Id).Take(5).ToListAsync();

        foreach (var id in candidates)
        {
            var claimed = await db.Set<JobRecord>()
                .Where(j => j.Id == id && ((j.ReservedAt == null && j.AvailableAt <= now) || j.ReservedAt <= expired))
                .ExecuteUpdateAsync(s => s.SetProperty(j => j.ReservedAt, now).SetProperty(j => j.Attempts, j => j.Attempts + 1));
            if (claimed == 1)
            {
                var record = await db.Set<JobRecord>().TagWith(ReadReplicaRouting.WriteTag).AsNoTracking().FirstAsync(j => j.Id == id);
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

    public async Task<long> Size(string queue) => await db.Set<JobRecord>().TagWith(ReadReplicaRouting.WriteTag).LongCountAsync(j => j.Queue == queue);

    public async Task<long> Clear(string queue) => await db.Set<JobRecord>().Where(j => j.Queue == queue).ExecuteDeleteAsync();
}

/// <summary>The failed_jobs table, on the default database connection for every queue driver.</summary>
internal sealed class FailedJobStore(DotBlazeDbContext db)
{
    public async Task Add(string connection, ReservedJob job, string uuid, Exception exception)
    {
        var now = Date.UtcNow.UtcDateTime;
        var text = exception.ToString();
        await new DatabaseConnection(db).Table("failed_jobs").Insert(new
        {
            uuid, connection, queue = job.Queue, payload = job.Payload, exception = text, failed_at = now,
        });
    }

    public Task<List<FailedJobRecord>> FailedJobs() => db.Set<FailedJobRecord>().TagWith(ReadReplicaRouting.WriteTag).AsNoTracking().OrderBy(f => f.Id).ToListAsync();

    public Task<int> DeleteFailed(long id) => db.Set<FailedJobRecord>().Where(f => f.Id == id).ExecuteDeleteAsync();

    public Task<int> Flush() => db.Set<FailedJobRecord>().ExecuteDeleteAsync();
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
