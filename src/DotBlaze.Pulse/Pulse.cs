using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.Pulse;

/// <summary>
/// Pulse: an at-a-glance performance dashboard at <c>/pulse</c>: server CPU, memory, and disk, the busiest users, slow requests,
/// queries, jobs, and outgoing requests, exceptions, queue throughput, and cache hit rates. Recording is on by default
/// (except in the Testing environment); the dashboard is open in Development, elsewhere to users the <c>viewPulse</c> gate allows.
/// </summary>
public static class Pulse
{
    internal static Func<HttpContext, Task<bool>>? AuthCallback;
    internal static Func<IAuthenticatable, PulseUser>? UserResolver;

    /// <summary>Decide who may open the dashboard (replaces the default: Development, or the <c>viewPulse</c> gate).</summary>
    public static void Auth(Func<HttpContext, Task<bool>> callback) => AuthCallback = callback;

    /// <inheritdoc cref="Auth(Func{HttpContext, Task{bool}})"/>
    public static void Auth(Func<HttpContext, bool> callback) => AuthCallback = c => Task.FromResult(callback(c));

    /// <summary>How a user appears on the Application Usage card (default: its Name and Email properties).</summary>
    public static void User(Func<IAuthenticatable, PulseUser> resolver) => UserResolver = resolver;

    /// <summary>Record a value of your own (shown nowhere by default; read it with <c>DB.Table("pulse_entries")</c>).</summary>
    public static void Record(string type, string key, long? value = null) => Facade.Resolve<PulseRecorder>().Add(type, key, value);

    /// <summary>Write the recorded entries now (they are written in the background, about every second).</summary>
    public static Task Flush() => Facade.Resolve<PulseRecorder>().Flush();
}

/// <summary>A user on the Application Usage card.</summary>
public sealed record PulseUser(string Name, string? Extra = null, string? Avatar = null);

public sealed class PulseServiceProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config)
    {
        Publishes(services, new Dictionary<string, string> { ["publish/Pulse.cs.stub"] = "config/Pulse.cs" }, "config", "pulse-config");
        MergeConfig(config, "pulse", new
        {
            path = "pulse",
            ignore_paths = new[] { "pulse*", "telescope*", "horizon*", "_dotblaze/*", "_live/*", "broadcasting*", "favicon.ico" },
            // Days of data to keep.
            trim_days = 7,
            recorders = new
            {
                servers = new { enabled = true, interval = 15, directories = Array.Empty<string>() },
                user_requests = new { enabled = true },
                user_jobs = new { enabled = true },
                slow_requests = new { enabled = true, threshold = 1000 },
                slow_queries = new { enabled = true, threshold = 1000 },
                slow_jobs = new { enabled = true, threshold = 1000 },
                slow_outgoing_requests = new { enabled = true, threshold = 1000 },
                exceptions = new { enabled = true },
                queues = new { enabled = true },
                cache_interactions = new { enabled = true },
            },
        });
        services.AddSingleton<PulseRecorder>();
        services.AddSingleton<PulseServers>();
        services.AddHostedService<PulseServerService>();
    }

    public override void Boot(WebApplication app)
    {
        var recorder = app.Services.GetRequiredService<PulseRecorder>();
        if (recorder.Enabled) recorder.Listen();

        var path = "/" + (app.Configuration["pulse:path"] ?? "pulse").Trim('/');
        Route.Name("pulse.").Prefix(path).Group(() =>
        {
            Route.Get<PulseController>("", c => c.Index).Name("index");
            Route.Get<PulseController>("/api/dashboard", c => c.Data);
        });
    }
}

[Migration("2026_11_27_000003_create_pulse_tables")]
public sealed class CreatePulseTables : Migration
{
    public override void Up()
    {
        Schema.Create("pulse_entries", t =>
        {
            t.Id();
            t.BigInteger("timestamp").Index();
            t.String("type", 64);
            t.Text("key");
            t.String("key_hash", 32);
            t.BigInteger("value").Nullable();
            t.Index("type", "timestamp");
            t.Index("key_hash");
        });
        Schema.Create("pulse_values", t =>
        {
            t.Id();
            t.BigInteger("timestamp").Index();
            t.String("type", 64);
            t.Text("key");
            t.String("key_hash", 32);
            t.Text("value");
            t.Unique("type", "key_hash");
        });
    }

    public override void Down()
    {
        Schema.DropIfExists("pulse_entries");
        Schema.DropIfExists("pulse_values");
    }
}

/// <summary>Records this server's CPU, memory, and disk usage every <c>pulse.recorders.servers.interval</c> seconds, until stopped.</summary>
public sealed class PulseCheckCommand(PulseServers servers, IConfiguration config) : Command
{
    public override string Signature => "pulse:check {--once : Record once and exit}";
    public override string Description => "Record this server's CPU, memory, and disk usage for Pulse (keep it running on servers without the web app)";

    public override async Task<int> Handle()
    {
        var interval = TimeSpan.FromSeconds(Math.Max(1, config.GetValue("pulse:recorders:servers:interval", 15)));
        do
        {
            await servers.Record();
            if (Flag("once")) break;
            try { await Task.Delay(interval, Stopping); } catch (OperationCanceledException) { }
        } while (!Stopping.IsCancellationRequested);
        return 0;
    }
}

public sealed class PulseClearCommand : Command
{
    public override string Signature => "pulse:clear";
    public override string Description => "Delete all data recorded by Pulse";

    public override async Task<int> Handle()
    {
        var entries = await DB.Table("pulse_entries").Delete();
        var values = await DB.Table("pulse_values").Delete();
        Info($"Deleted {entries + values} Pulse records.");
        return 0;
    }
}

internal sealed record PulseEntry(long Timestamp, string Type, string Key, long? Value);

/// <summary>Turns framework events into entries and writes them in the background.</summary>
internal sealed class PulseRecorder
{
    readonly IServiceProvider services;
    readonly IConfiguration config;
    readonly string[] ignorePaths;
    RecordingBuffer<PulseEntry>? buffer;
    long lastTrim;

    public PulseRecorder(IServiceProvider services, IConfiguration config, IHostEnvironment env)
    {
        this.services = services;
        this.config = config;
        Enabled = config.GetValue<bool?>("pulse:enabled") ?? !env.IsEnvironment("Testing");
        ignorePaths = config.GetSection("pulse:ignore_paths").Get<string[]>() ?? [];
    }

    /// <summary><c>pulse.enabled</c>; default: on, except in the Testing environment.</summary>
    public bool Enabled { get; }

    bool On(string recorder) => config.GetValue($"pulse:recorders:{recorder}:enabled", true);
    int Threshold(string recorder) => config.GetValue($"pulse:recorders:{recorder}:threshold", 1000);

    internal static string Hash(string key) => Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();

    public void Listen()
    {
        buffer = new RecordingBuffer<PulseEntry>(services, Write);
        var hub = services.GetRequiredService<InstrumentationHub>();
        hub.Listen<RequestHandled>(Request);
        if (On("slow_queries")) hub.Listen<QueryExecuted>(e =>
        {
            if (e.Duration.TotalMilliseconds >= Threshold("slow_queries") && !IgnoredRequest()) Add("slow_query", e.Sql, (long)e.Duration.TotalMilliseconds);
        });
        if (On("exceptions")) hub.Listen<ExceptionReported>(e =>
        {
            var frame = new System.Diagnostics.StackTrace(e.Exception, true).GetFrames().FirstOrDefault(f => f.GetFileName() is not null);
            var location = frame is not null ? $"{Path.GetFileName(frame.GetFileName())}:{frame.GetFileLineNumber()}" : e.Exception.TargetSite?.DeclaringType?.Name;
            Add("exception", JsonSerializer.Serialize(new[] { e.Exception.GetType().FullName, location }), null);
        });
        if (On("queues"))
        {
            hub.Listen<JobQueued>(e => Add("queued", $"{e.Connection}:{e.Queue}", null));
            hub.Listen<JobProcessing>(e => { if (e.Connection != "sync") Add("processing", $"{e.Connection}:{e.Queue}", null); });
            hub.Listen<JobProcessed>(e => { if (e.Connection != "sync") Add("processed", $"{e.Connection}:{e.Queue}", null); });
            hub.Listen<JobReleased>(e => Add("released", $"{e.Connection}:{e.Queue}", null));
            hub.Listen<JobFailed>(e => { if (e.Connection != "sync") Add("failed", $"{e.Connection}:{e.Queue}", null); });
        }
        if (On("slow_jobs"))
        {
            hub.Listen<JobProcessed>(e => SlowJob(e.Name, e.Duration));
            hub.Listen<JobFailed>(e => SlowJob(e.Name, e.Duration));
        }
        if (On("user_jobs")) hub.Listen<JobQueued>(_ => { if (CurrentUserId() is { } id) Add("user_job", id, null); });
        if (On("slow_outgoing_requests")) hub.Listen<HttpClientRequestSent>(e =>
        {
            if (e.Duration.TotalMilliseconds < Threshold("slow_outgoing_requests")) return;
            var uri = e.Request.RequestUri;
            var url = uri is null ? "?" : uri.GetLeftPart(UriPartial.Path);
            Add("slow_outgoing_request", JsonSerializer.Serialize(new[] { e.Request.Method.Method, url }), (long)e.Duration.TotalMilliseconds);
        });
        if (On("cache_interactions"))
        {
            hub.Listen<CacheHit>(e => { if (!Internal(e.Key)) Add("cache_hit", e.Key, null); });
            hub.Listen<CacheMissed>(e => { if (!Internal(e.Key)) Add("cache_miss", e.Key, null); });
        }
    }

    static bool Internal(string key) => key.StartsWith("telescope:", StringComparison.Ordinal) || key.StartsWith("queue-manager:", StringComparison.Ordinal)
                                        || key.StartsWith("unique-job:", StringComparison.Ordinal) || key.StartsWith("presence:", StringComparison.Ordinal) || key.StartsWith("schedule-", StringComparison.Ordinal);

    void SlowJob(string name, TimeSpan duration)
    {
        if (duration.TotalMilliseconds >= Threshold("slow_jobs")) Add("slow_job", name, (long)duration.TotalMilliseconds);
    }

    bool IgnoredRequest() =>
        ServiceScope.TryCurrent?.GetService<IHttpContextAccessor>()?.HttpContext is { } context && Ignored(context.Request.Path);

    bool Ignored(PathString path)
    {
        var value = path.Value?.TrimStart('/') ?? "";
        return ignorePaths.Any(p => p.EndsWith('*')
            ? value.StartsWith(p.TrimStart('/')[..^1], StringComparison.OrdinalIgnoreCase)
            : string.Equals(p.TrimStart('/'), value, StringComparison.OrdinalIgnoreCase));
    }

    static string? CurrentUserId()
    {
        try
        {
            var services = ServiceScope.TryCurrent;
            if (services?.GetService<IHttpContextAccessor>()?.HttpContext is null) return null;
            return services.GetService<AuthManager>()?.User?.GetAuthIdentifier() is { } id ? Convert.ToString(id, System.Globalization.CultureInfo.InvariantCulture) : null;
        }
        catch (Exception) { return null; }
    }

    void Request(RequestHandled e)
    {
        if (Ignored(e.Context.Request.Path)) return;
        string? user = null;
        try
        {
            if (e.Context.RequestServices.GetService<AuthManager>()?.User?.GetAuthIdentifier() is { } id)
                user = Convert.ToString(id, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception) { }
        if (user is not null && On("user_requests")) Add("user_request", user, null);

        var ms = (long)e.Duration.TotalMilliseconds;
        if (!On("slow_requests") || ms < Threshold("slow_requests")) return;
        var route = (e.Context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText is { } pattern ? "/" + pattern.TrimStart('/') : e.Context.Request.Path.Value ?? "/";
        Add("slow_request", JsonSerializer.Serialize(new[] { e.Context.Request.Method, route, e.Context.GetEndpoint()?.DisplayName }), ms);
        if (user is not null) Add("slow_user_request", user, null);
    }

    public void Add(string type, string key, long? value)
    {
        if (Instrumentation.IsPaused) return;
        buffer?.Add(new PulseEntry(Date.UtcNow.ToUnixTimeSeconds(), type, key, value));
    }

    public Task Flush() => buffer?.Flush() ?? Task.CompletedTask;

    async Task Write(IReadOnlyList<PulseEntry> entries)
    {
        // 300 rows × 5 columns stays under SQL Server's 2,100 parameters.
        foreach (var chunk in entries.Chunk(300))
            await DB.Table("pulse_entries").Insert(chunk.Select(e => new Dictionary<string, object?>
            {
                ["timestamp"] = e.Timestamp, ["type"] = e.Type, ["key"] = e.Key, ["key_hash"] = Hash(e.Key), ["value"] = e.Value,
            }).ToList());
        await Trim();
    }

    internal async Task Trim()
    {
        var now = Date.UtcNow.ToUnixTimeSeconds();
        if (now - Interlocked.Read(ref lastTrim) < 600) return;
        Interlocked.Exchange(ref lastTrim, now);
        var before = now - config.GetValue("pulse:trim_days", 7) * 86400L;
        await DB.Table("pulse_entries").Where("timestamp", "<", before).Delete();
        await DB.Table("pulse_values").Where("timestamp", "<", before).Delete();
    }
}

/// <summary>This server's CPU, memory, and disk usage (pulse_values "system", and cpu/memory entries for the graphs).</summary>
public sealed class PulseServers(IServiceProvider services, IConfiguration config, IHostEnvironment env)
{
    (ulong Idle, ulong Total)? lastCpu;
    (TimeSpan Cpu, long At)? lastProcess;

    string Name => config["pulse:recorders:servers:server_name"] is { Length: > 0 } name ? name : Environment.MachineName;

    /// <summary>Take a reading and store it.</summary>
    public async Task Record()
    {
        var cpu = Cpu();
        var (used, total) = Memory();
        var storage = Directories().Select(d =>
        {
            try
            {
                var drive = new DriveInfo(d);
                return new { directory = d, total = drive.TotalSize / 1024 / 1024, used = (drive.TotalSize - drive.AvailableFreeSpace) / 1024 / 1024 };
            }
            catch (Exception) { return null; }
        }).Where(s => s is not null).ToList();
        var now = Date.UtcNow.ToUnixTimeSeconds();
        var name = Name;
        var value = JsonSerializer.Serialize(new { name, cpu, memory_used = used, memory_total = total, storage }, JsonSerializerOptions.Web);

        await ServiceScope.Run(services, async () =>
        {
            using var _ = Instrumentation.Pause();
            await DB.Table("pulse_values").Upsert(new Dictionary<string, object?>
            {
                ["timestamp"] = now, ["type"] = "system", ["key"] = name, ["key_hash"] = PulseRecorder.Hash(name), ["value"] = value,
            }, ["type", "key_hash"]);
            await DB.Table("pulse_entries").Insert(new List<Dictionary<string, object?>>
            {
                new() { ["timestamp"] = now, ["type"] = "cpu", ["key"] = name, ["key_hash"] = PulseRecorder.Hash(name), ["value"] = (long)Math.Round(cpu) },
                new() { ["timestamp"] = now, ["type"] = "memory", ["key"] = name, ["key_hash"] = PulseRecorder.Hash(name), ["value"] = used },
            });
        });
    }

    IEnumerable<string> Directories()
    {
        var configured = config.GetSection("pulse:recorders:servers:directories").Get<string[]>() ?? [];
        return configured.Length > 0 ? configured : [Path.GetPathRoot(env.ContentRootPath) ?? "/"];
    }

    /// <summary>System CPU usage in percent (Linux: /proc/stat; elsewhere: this process's share of all cores).</summary>
    double Cpu()
    {
        try
        {
            if (File.Exists("/proc/stat"))
            {
                static (ulong, ulong) Read()
                {
                    var parts = File.ReadLines("/proc/stat").First().Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(ulong.Parse).ToArray();
                    var idle = parts[3] + (parts.Length > 4 ? parts[4] : 0);
                    return (idle, parts.Aggregate(0UL, (a, b) => a + b));
                }
                var previous = lastCpu;
                if (previous is null)
                {
                    previous = Read();
                    Thread.Sleep(200);
                }
                var current = Read();
                lastCpu = current;
                var total = current.Item2 - previous.Value.Total;
                return total == 0 ? 0 : Math.Round(100.0 * (1 - (double)(current.Item1 - previous.Value.Idle) / total), 1);
            }
        }
        catch (Exception) { /* fall back to the process */ }

        var process = System.Diagnostics.Process.GetCurrentProcess();
        var now = (Cpu: process.TotalProcessorTime, At: Environment.TickCount64);
        var last = lastProcess;
        lastProcess = now;
        if (last is null) return 0;
        var elapsed = (now.At - last.Value.At) * Environment.ProcessorCount;
        return elapsed <= 0 ? 0 : Math.Round(Math.Min(100, 100.0 * (now.Cpu - last.Value.Cpu).TotalMilliseconds / elapsed), 1);
    }

    /// <summary>Used and total memory in megabytes (Linux: /proc/meminfo; elsewhere: this process and the memory available to it).</summary>
    static (long Used, long Total) Memory()
    {
        try
        {
            if (File.Exists("/proc/meminfo"))
            {
                var values = File.ReadLines("/proc/meminfo").Select(l => l.Split(':')).Where(p => p.Length == 2)
                    .ToDictionary(p => p[0].Trim(), p => long.Parse(p[1].Trim().Split(' ')[0]));
                var total = values["MemTotal"] / 1024;
                var available = (values.TryGetValue("MemAvailable", out var a) ? a : values["MemFree"]) / 1024;
                return (total - available, total);
            }
        }
        catch (Exception) { /* fall back to the process */ }
        return (Environment.WorkingSet / 1024 / 1024, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1024 / 1024);
    }
}

/// <summary>Records the server's load while the web app runs (servers without it run <c>pulse:check</c>).</summary>
internal sealed class PulseServerService(PulseServers servers, PulseRecorder recorder, IConfiguration config, ILogger<PulseServerService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!recorder.Enabled || !config.GetValue("pulse:recorders:servers:enabled", true)) return;
        var interval = TimeSpan.FromSeconds(Math.Max(1, config.GetValue("pulse:recorders:servers:interval", 15)));
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await servers.Record(); }
            catch (Exception e) { log.LogDebug(e, "Recording the server's load failed"); }
            try { await Task.Delay(interval, stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }
}
