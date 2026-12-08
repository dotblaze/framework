using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.Horizon;

/// <summary>
/// Horizon: a dashboard for the queues, at <c>/horizon</c>. It shows the <c>queue:manager</c> supervisors and their workers,
/// the workload per queue, recent, pending, and failed jobs, batches, and metrics. Open to everyone in the Development
/// environment; elsewhere to users the <c>viewHorizon</c> gate allows.
/// </summary>
public static class Horizon
{
    internal static Func<HttpContext, Task<bool>>? AuthCallback;

    /// <summary>Decide who may open the dashboard (replaces the default: Development, or the <c>viewHorizon</c> gate).</summary>
    public static void Auth(Func<HttpContext, Task<bool>> callback) => AuthCallback = callback;

    /// <inheritdoc cref="Auth(Func{HttpContext, Task{bool}})"/>
    public static void Auth(Func<HttpContext, bool> callback) => AuthCallback = c => Task.FromResult(callback(c));

    /// <summary>Write the recorded job events now (they are written in the background, about every second).</summary>
    public static Task Flush() => Facade.Resolve<HorizonRecorder>().Flush();
}

public sealed class HorizonServiceProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config)
    {
        Publishes(services, new Dictionary<string, string> { ["publish/Horizon.cs.stub"] = "config/Horizon.cs" }, "config", "horizon-config");
        MergeConfig(config, "horizon", new
        {
            enabled = true,
            path = "horizon",
            // Minutes to keep recorded jobs.
            trim = new { recent = 60, completed = 60, failed = 10080 },
        });
        services.AddSingleton<HorizonRecorder>();
    }

    public override void Boot(WebApplication app)
    {
        var config = app.Configuration;
        if (config.GetValue("horizon:enabled", true)) app.Services.GetRequiredService<HorizonRecorder>().Listen();

        var path = "/" + (config["horizon:path"] ?? "horizon").Trim('/');
        Route.Name("horizon.").Prefix(path).Group(() =>
        {
            Route.Get<HorizonController>("", c => c.Index).Name("index");
            Route.Get<HorizonController>("/api/stats", c => c.Stats);
            Route.Get<HorizonController>("/api/workload", c => c.Workload);
            Route.Get<HorizonController>("/api/masters", c => c.Masters);
            Route.Get<HorizonController>("/api/jobs/{status}", c => c.Jobs);
            Route.Get<HorizonController>("/api/job/{uuid}", c => c.Job);
            Route.Get<HorizonController>("/api/failed", c => c.Failed);
            Route.Get<HorizonController>("/api/failed/{id:long}", c => c.FailedJob);
            Route.Post<HorizonController>("/api/failed/{id:long}/retry", c => c.Retry);
            Route.Post<HorizonController>("/api/failed/retry-all", c => c.RetryAll);
            Route.Delete<HorizonController>("/api/failed/{id:long}", c => c.Forget);
            Route.Get<HorizonController>("/api/metrics", c => c.Metrics);
            Route.Get<HorizonController>("/api/batches", c => c.Batches);
        });
    }
}

[Migration("2026_11_27_000001_create_horizon_jobs_table")]
public sealed class CreateHorizonJobsTable : Migration
{
    public override void Up() => Schema.Create("horizon_jobs", t =>
    {
        t.Id();
        t.String("uuid", 64).Unique();
        t.String("name");
        t.String("connection", 100);
        t.String("queue");
        t.Text("payload");
        t.String("status", 20).Index();
        t.Integer("attempts");
        t.Text("exception").Nullable();
        t.Double("runtime").Nullable();
        t.BigInteger("queued_at").Index();
        t.BigInteger("reserved_at").Nullable();
        t.BigInteger("completed_at").Nullable().Index();
        t.BigInteger("failed_at").Nullable();
    });

    public override void Down() => Schema.DropIfExists("horizon_jobs");
}

/// <summary>Deletes every job Horizon recorded (not the queues themselves, nor failed_jobs).</summary>
public sealed class HorizonClearCommand : Command
{
    public override string Signature => "horizon:clear";
    public override string Description => "Delete the jobs recorded by the Horizon dashboard";

    public override async Task<int> Handle()
    {
        var deleted = await DB.Table("horizon_jobs").Delete();
        Info($"Deleted {deleted} recorded jobs.");
        return 0;
    }
}

/// <summary>Records the life of every queued job (not sync ones) in horizon_jobs, in the background.</summary>
internal sealed class HorizonRecorder(IServiceProvider services, IConfiguration config)
{
    internal sealed record Change(string Uuid, string Name, string Connection, string Queue, string Payload, string Status, int Attempts,
        long At, double? Runtime = null, string? Exception = null);

    RecordingBuffer<Change>? buffer;
    long lastTrim;

    RecordingBuffer<Change> Buffer => buffer ??= new RecordingBuffer<Change>(services, Write);

    public void Listen()
    {
        var hub = services.GetRequiredService<InstrumentationHub>();
        _ = Buffer;
        hub.Listen<JobQueued>(e => Add(e, "pending", 0));
        hub.Listen<JobProcessing>(e => Add(e, "reserved", e.Attempt));
        hub.Listen<JobProcessed>(e => Add(e, "completed", e.Attempt, e.Duration));
        hub.Listen<JobReleased>(e => Add(e, "pending", e.Attempt, e.Duration, e.Exception));
        hub.Listen<JobFailed>(e => Add(e, "failed", e.Attempt, e.Duration, e.Exception));
    }

    void Add(JobEvent e, string status, int attempts, TimeSpan? runtime = null, Exception? exception = null)
    {
        if (e.Connection == "sync" || e.Uuid.Length == 0) return;
        Buffer.Add(new Change(e.Uuid, e.Name, e.Connection, e.Queue, e.Payload, status, attempts,
            Date.UtcNow.ToUnixTimeMilliseconds(), runtime?.TotalMilliseconds, exception?.ToString()));
    }

    public Task Flush() => buffer?.Flush() ?? Task.CompletedTask;

    async Task Write(IReadOnlyList<Change> changes)
    {
        foreach (var c in changes)
        {
            var values = new Dictionary<string, object?> { ["status"] = c.Status, ["attempts"] = c.Attempts };
            switch (c.Status)
            {
                case "pending" when c.Attempts == 0:   // queued (again, when a failed job is retried)
                    values["exception"] = null; values["runtime"] = null; values["reserved_at"] = null; values["completed_at"] = null; values["failed_at"] = null;
                    break;
                case "reserved": values["reserved_at"] = c.At; break;
                case "completed": values["completed_at"] = c.At; values["runtime"] = c.Runtime; break;
                case "failed": values["failed_at"] = c.At; values["runtime"] = c.Runtime; values["exception"] = c.Exception; break;
                case "pending" when c.Exception is not null: values["exception"] = c.Exception; break;
            }
            // A job pushed before Horizon was installed (or by another app) is added when a worker picks it up.
            if (c.Status == "pending" && c.Attempts == 0 || await DB.Table("horizon_jobs").Where("uuid", c.Uuid).Update(values) == 0)
            {
                values["uuid"] = c.Uuid;
                values["name"] = c.Name;
                values["connection"] = c.Connection;
                values["queue"] = c.Queue;
                values["payload"] = c.Payload;
                values["queued_at"] = c.At;
                await DB.Table("horizon_jobs").Upsert(values, ["uuid"], [.. values.Keys.Where(k => k is not ("uuid" or "queued_at" or "payload"))]);
            }
        }
        await Trim();
    }

    async Task Trim()
    {
        var now = Date.UtcNow.ToUnixTimeMilliseconds();
        if (now - lastTrim < 60_000) return;
        lastTrim = now;
        long Minutes(string key, int fallback) => now - config.GetValue($"horizon:trim:{key}", fallback) * 60_000L;
        await DB.Table("horizon_jobs").Where("status", "completed").Where("completed_at", "<", Minutes("completed", 60)).Delete();
        await DB.Table("horizon_jobs").WhereIn("status", new[] { "pending", "reserved" }).Where("queued_at", "<", Minutes("recent", 60)).Delete();
        await DB.Table("horizon_jobs").Where("status", "failed").Where("failed_at", "<", Minutes("failed", 10080)).Delete();
    }
}

public sealed class HorizonController(IConfiguration config, IHostEnvironment env) : Controller
{
    static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    static long Now => Date.UtcNow.ToUnixTimeMilliseconds();

    static ContentResult Data(object value) => new() { Content = JsonSerializer.Serialize(value, JsonOptions), ContentType = "application/json", StatusCode = 200 };

    async Task<IActionResult?> Denied() =>
        await Dashboard.Authorized(HttpContext, "viewHorizon", Horizon.AuthCallback) ? null : new StatusCodeResult(403);

    static TableQuery Table() => DB.Table("horizon_jobs");
    /// <summary>A quoted column for raw SQL (Oracle folds unquoted names to upper case).</summary>
    static string Column(string name) => DB.Connection().Quote(name);

    public async Task<IActionResult> Index()
    {
        if (await Denied() is { } denied) return denied;
        using var stream = typeof(Horizon).Assembly.GetManifestResourceStream("DotBlaze.Horizon.horizon.js")!;
        var script = await new StreamReader(stream).ReadToEndAsync();
        var path = "/" + (config["horizon:path"] ?? "horizon").Trim('/');
        return Content(Dashboard.Page(HttpContext, (config["app:name"] ?? "DotBlaze") + " – Horizon", path,
            """<div class="db-shell"><aside class="db-side"><div class="db-brand">Horizon</div><nav class="db-nav" id="nav"></nav></aside><main class="db-main" id="main"></main></div>""",
            script), "text/html; charset=utf-8");
    }

    public async Task<IActionResult> Stats()
    {
        if (await Denied() is { } denied) return denied;
        var managers = await ManagerStatus.All(env);
        var active = managers.Where(m => Now - m.UpdatedAt.ToUnixTimeMilliseconds() < 20_000).ToList();
        var hourAgo = Now - 3_600_000;
        var completed = await Table().Where("status", "completed").Where("completed_at", ">=", hourAgo).Count();
        var lastMinute = await Table().Where("status", "completed").Where("completed_at", ">=", Now - 60_000).Count();
        var weekAgo = Date.UtcNow.UtcDateTime.AddDays(-7);
        var failed = await DB.Table("failed_jobs").Where("failed_at", ">=", weekAgo).Count();
        var queues = await QueueStats();
        var workload = await WorkloadRows(active);
        return Data(new
        {
            status = active.Count == 0 ? "inactive" : active.All(m => m.Stopping) ? "stopping" : "running",
            managers = active.Count,
            supervisors = active.Sum(m => m.Supervisors.Count),
            processes = active.Sum(m => m.Supervisors.Sum(s => s.Queues.Sum(q => q.Running))),
            jobsPerMinute = lastMinute,
            recentJobs = completed + await Table().WhereIn("status", new[] { "pending", "reserved" }).Count(),
            completedJobs = completed,
            failedJobs = failed,
            maxWait = workload.OrderByDescending(w => w.Wait ?? 0).Select(w => new { queue = w.Queue, seconds = w.Wait }).FirstOrDefault(w => w.seconds > 0),
            maxRuntime = queues.OrderByDescending(q => q.Runtime).Select(q => new { queue = q.Queue, ms = q.Runtime }).FirstOrDefault(),
            maxThroughput = queues.OrderByDescending(q => q.Count).Select(q => new { queue = q.Queue, count = q.Count }).FirstOrDefault(),
        });
    }

    sealed record QueueStat(string Queue, long Count, double Runtime);

    static async Task<List<QueueStat>> QueueStats() =>
        [.. (await Table().Select("queue", DB.Raw("COUNT(*) AS jobs"), DB.Raw($"AVG({Column("runtime")}) AS runtime"))
            .Where("status", "completed").Where("completed_at", ">=", Now - 3_600_000).GroupBy("queue").Get())
            .Select(r => new QueueStat((string)r["queue"]!, Convert.ToInt64(r["jobs"]), r["runtime"] is null ? 0 : Convert.ToDouble(r["runtime"])))];

    sealed record WorkloadRow(string Connection, string Queue, long Pending, int Processes, double? Wait);

    async Task<List<WorkloadRow>> WorkloadRows(List<ManagerStatus> managers)
    {
        // Queues the supervisors work, plus queues with recorded jobs.
        var queues = new Dictionary<(string Connection, string Queue), int>();
        foreach (var supervisor in managers.SelectMany(m => m.Supervisors))
            foreach (var pool in supervisor.Queues)
                foreach (var queue in pool.Name.Split(','))
                {
                    var key = (supervisor.Connection ?? DefaultConnection, queue);
                    queues[key] = queues.GetValueOrDefault(key) + pool.Running;
                }
        foreach (var supervisor in SupervisorOptions.Load(config, env.EnvironmentName))
            foreach (var queue in supervisor.Queue)
                queues.TryAdd((supervisor.Connection ?? DefaultConnection, queue), 0);
        foreach (var row in await Table().Select("connection", "queue").Distinct().Get())
            queues.TryAdd(((string)row["connection"]!, (string)row["queue"]!), 0);

        var runtimes = (await QueueStats()).ToDictionary(q => q.Queue, q => q.Runtime);
        var manager = (QueueManager)ServiceScope.Current.GetRequiredService<IQueue>();
        var rows = new List<WorkloadRow>();
        foreach (var ((connection, queue), processes) in queues.OrderBy(q => q.Key.Queue, StringComparer.Ordinal))
        {
            if (connection == "sync" || !config.GetSection($"queue:connections:{connection}").Exists() && connection != DefaultConnection) continue;
            long pending;
            try { pending = await manager.Workable(connection).Size(queue); }
            catch (Exception) { continue; }
            double? wait = runtimes.TryGetValue(queue, out var runtime) && pending > 0 ? pending * runtime / 1000 / Math.Max(1, processes) : null;
            rows.Add(new WorkloadRow(connection, queue, pending, processes, wait));
        }
        return rows;
    }

    string DefaultConnection => config["queue:default"] ?? "sync";

    public async Task<IActionResult> Workload()
    {
        if (await Denied() is { } denied) return denied;
        var managers = (await ManagerStatus.All(env)).Where(m => Now - m.UpdatedAt.ToUnixTimeMilliseconds() < 20_000).ToList();
        return Data((await WorkloadRows(managers)).Select(w => new { connection = w.Connection, queue = w.Queue, pending = w.Pending, processes = w.Processes, wait = w.Wait }));
    }

    public async Task<IActionResult> Masters()
    {
        if (await Denied() is { } denied) return denied;
        var managers = await ManagerStatus.All(env);
        return Data(managers.OrderBy(m => m.Host).ThenBy(m => m.Pid).Select(m => new
        {
            name = $"{m.Host}:{m.Pid}",
            host = m.Host,
            pid = m.Pid,
            environment = m.Environment,
            status = Now - m.UpdatedAt.ToUnixTimeMilliseconds() >= 20_000 ? "inactive" : m.Stopping ? "stopping" : "running",
            startedAt = m.StartedAt.ToUnixTimeMilliseconds(),
            updatedAt = m.UpdatedAt.ToUnixTimeMilliseconds(),
            supervisors = m.Supervisors.Select(s => new
            {
                name = s.Name, connection = s.Connection, balance = s.Balance, maxProcesses = s.MaxProcesses,
                processes = s.Queues.Sum(q => q.Running),
                queues = s.Queues.Select(q => new { name = q.Name, workers = q.Workers, running = q.Running, pending = q.Pending, runtime = q.RuntimeMs }),
            }),
        }));
    }

    public async Task<IActionResult> Jobs(string status, int page = 1)
    {
        if (await Denied() is { } denied) return denied;
        var query = Table();
        query = status switch
        {
            "pending" => query.WhereIn("status", new[] { "pending", "reserved" }).OrderByDesc("queued_at"),
            "completed" => query.Where("status", "completed").OrderByDesc("completed_at"),
            "failed" => query.Where("status", "failed").OrderByDesc("failed_at"),
            _ => query.OrderByDesc("queued_at"),
        };
        const int perPage = 50;
        var rows = await query.Select("uuid", "name", "connection", "queue", "status", "attempts", "runtime", "queued_at", "reserved_at", "completed_at", "failed_at")
            .ForPage(page, perPage + 1).Get();
        return Data(new { jobs = rows.Take(perPage).Select(Shape), page, more = rows.Count > perPage });
    }

    static object Shape(Dictionary<string, object?> r) => new
    {
        uuid = r["uuid"], name = r["name"], connection = r["connection"], queue = r["queue"], status = r["status"],
        attempts = Convert.ToInt32(r["attempts"]), runtime = r["runtime"] is null ? (double?)null : Convert.ToDouble(r["runtime"]),
        queuedAt = Long(r["queued_at"]), reservedAt = Long(r["reserved_at"]), completedAt = Long(r["completed_at"]), failedAt = Long(r["failed_at"]),
    };

    static long? Long(object? value) => value is null ? null : Convert.ToInt64(value);

    public async Task<IActionResult> Job(string uuid)
    {
        if (await Denied() is { } denied) return denied;
        var row = await Table().Where("uuid", uuid).First();
        if (row is null) return NotFound();
        return Data(new { job = Shape(row), payload = Payload((string)row["payload"]!), exception = row["exception"], tags = Tags((string)row["payload"]!) });
    }

    static object? Payload(string payload)
    {
        try { return JsonSerializer.Deserialize<JsonElement>(payload); }
        catch (JsonException) { return payload; }
    }

    // Like Horizon's automatic tags: the models in the payload ("App.Models.User:1") are stored as { "id": ... } references.
    static List<string> Tags(string payload)
    {
        var tags = new List<string>();
        try
        {
            using var document = JsonDocument.Parse(payload);
            if (!document.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) return tags;
            foreach (var property in data.EnumerateObject())
                if (property.Value.ValueKind == JsonValueKind.Object && property.Value.TryGetProperty("id", out var id) && property.Value.EnumerateObject().Count() == 1)
                    tags.Add($"{char.ToUpperInvariant(property.Name[0])}{property.Name[1..]}:{id}");
        }
        catch (JsonException) { }
        return tags;
    }

    public async Task<IActionResult> Failed(int page = 1, string? search = null)
    {
        if (await Denied() is { } denied) return denied;
        const int perPage = 50;
        var query = DB.Table("failed_jobs").Select("id", "uuid", "connection", "queue", "payload", "exception", "failed_at").OrderByDesc("id");
        if (search is { Length: > 0 }) query = query.Where("payload", "like", $"%{search}%");
        var rows = await query.ForPage(page, perPage + 1).Get();
        return Data(new
        {
            jobs = rows.Take(perPage).Select(r => new
            {
                id = Convert.ToInt64(r["id"]), uuid = r["uuid"], connection = r["connection"], queue = r["queue"],
                name = Name((string)r["payload"]!), failedAt = Timestamp(r["failed_at"]),
                exception = FirstLine((string?)r["exception"]),
            }),
            page,
            more = rows.Count > perPage,
            total = await DB.Table("failed_jobs").Count(),
        });
    }

    static string Name(string payload)
    {
        try { return JsonDocument.Parse(payload).RootElement.GetProperty("displayName").GetString() ?? "?"; }
        catch (Exception) { return "?"; }
    }

    static string? FirstLine(string? text) => text?.Split('\n', 2)[0].Trim();

    static long? Timestamp(object? value) => value switch
    {
        null => null,
        DateTime d => new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
        DateTimeOffset d => d.ToUnixTimeMilliseconds(),
        string s when DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var d)
            => new DateTimeOffset(d).ToUnixTimeMilliseconds(),
        _ => null,
    };

    public async Task<IActionResult> FailedJob(long id)
    {
        if (await Denied() is { } denied) return denied;
        var row = await DB.Table("failed_jobs").Where("id", id).First();
        if (row is null) return NotFound();
        var payload = (string)row["payload"]!;
        return Data(new
        {
            id, uuid = row["uuid"], connection = row["connection"], queue = row["queue"], name = Name(payload),
            failedAt = Timestamp(row["failed_at"]), exception = row["exception"], payload = Payload(payload), tags = Tags(payload),
        });
    }

    public async Task<IActionResult> Retry(long id)
    {
        if (await Denied() is { } denied) return denied;
        var retried = await ((QueueManager)ServiceScope.Current.GetRequiredService<IQueue>()).Retry(id);
        return Data(new { retried });
    }

    public async Task<IActionResult> RetryAll()
    {
        if (await Denied() is { } denied) return denied;
        var retried = await ((QueueManager)ServiceScope.Current.GetRequiredService<IQueue>()).Retry(null);
        return Data(new { retried });
    }

    public async Task<IActionResult> Forget(long id)
    {
        if (await Denied() is { } denied) return denied;
        var deleted = await DB.Table("failed_jobs").Where("id", id).Delete();
        return Data(new { deleted });
    }

    public async Task<IActionResult> Metrics()
    {
        if (await Denied() is { } denied) return denied;
        var since = Now - 3_600_000;
        var runtime = Column("runtime");
        var jobs = await Table().Select("name", DB.Raw("COUNT(*) AS jobs"), DB.Raw($"AVG({runtime}) AS runtime"), DB.Raw($"MAX({runtime}) AS slowest"))
            .Where("status", "completed").Where("completed_at", ">=", since).GroupBy("name").Get();
        var failures = (await Table().Select("name", DB.Raw("COUNT(*) AS jobs")).Where("status", "failed").Where("failed_at", ">=", since).GroupBy("name").Get())
            .ToDictionary(r => (string)r["name"]!, r => Convert.ToInt64(r["jobs"]));
        var queues = await QueueStats();

        // Completed jobs per minute over the last hour.
        var completedAt = Column("completed_at");
        var bucket = DB.Connection().Dialect switch
        {
            "mysql" => $"({completedAt} DIV 60000)",
            "oracle" => $"FLOOR({completedAt} / 60000)",   // Oracle divides NUMBERs exactly
            _ => $"({completedAt} / 60000)",
        };
        var perMinute = (await Table().Select(DB.Raw($"{bucket} AS minute"), DB.Raw("COUNT(*) AS jobs"))
                .Where("status", "completed").Where("completed_at", ">=", since).GroupBy(DB.Raw(bucket)).Get())
            .ToDictionary(r => Convert.ToInt64(r["minute"]), r => Convert.ToInt64(r["jobs"]));
        var current = Now / 60000;
        var throughput = Enumerable.Range(0, 60).Select(i => perMinute.GetValueOrDefault(current - 59 + i)).ToList();

        return Data(new
        {
            jobs = jobs.Select(r => new
            {
                name = (string)r["name"]!, count = Convert.ToInt64(r["jobs"]),
                runtime = r["runtime"] is null ? 0 : Convert.ToDouble(r["runtime"]), slowest = r["slowest"] is null ? 0 : Convert.ToDouble(r["slowest"]),
                failed = failures.GetValueOrDefault((string)r["name"]!),
            }).Concat(failures.Keys.Where(f => !jobs.Any(j => (string)j["name"]! == f))
                .Select(f => new { name = f, count = 0L, runtime = 0d, slowest = 0d, failed = failures[f] }))
              .OrderByDescending(j => j.count),
            queues = queues.OrderByDescending(q => q.Count).Select(q => new { queue = q.Queue, count = q.Count, runtime = q.Runtime }),
            throughput,
        });
    }

    public async Task<IActionResult> Batches(int page = 1)
    {
        if (await Denied() is { } denied) return denied;
        const int perPage = 50;
        var rows = await DB.Table("job_batches").OrderByDesc("created_at").ForPage(page, perPage + 1).Get();
        return Data(new
        {
            batches = rows.Take(perPage).Select(r => new
            {
                id = r["id"], name = r["name"], total = Convert.ToInt64(r["total_jobs"]), pending = Convert.ToInt64(r["pending_jobs"]),
                failed = Convert.ToInt64(r["failed_jobs"]),
                cancelledAt = Long(r["cancelled_at"]) * 1000, createdAt = Long(r["created_at"]) * 1000, finishedAt = Long(r["finished_at"]) * 1000,
            }),
            page,
            more = rows.Count > perPage,
        });
    }
}
