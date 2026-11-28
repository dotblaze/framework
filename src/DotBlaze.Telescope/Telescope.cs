using System.Collections.Immutable;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.Telescope;

/// <summary>One recorded entry: a request, query, exception, log, job, mail, ... <see cref="Content"/> depends on <see cref="Type"/>.</summary>
public sealed class TelescopeEntry(string type, Dictionary<string, object?> content)
{
    public string Uuid { get; init; } = Guid.NewGuid().ToString();
    /// <summary>request, command, schedule, job, exception, log, query, event, mail, notification, cache, gate, http-client.</summary>
    public string Type => type;
    public Dictionary<string, object?> Content => content;
    /// <summary>Entries recorded during the same request, job, or command share a batch id.</summary>
    public string BatchId { get; internal set; } = "";
    public string? FamilyHash { get; internal set; }
    public List<string> Tags { get; } = [];
    public long CreatedAt { get; init; } = Date.UtcNow.ToUnixTimeMilliseconds();
}

/// <summary>
/// Telescope: records what happens in the app (requests, exceptions, logs, queries, jobs, mail, notifications, cache,
/// events, gates, outgoing HTTP, commands, scheduled tasks) and shows it at <c>/telescope</c>. Recording is on by default
/// only in the Development environment (<c>telescope.enabled</c>). The dashboard is open in Development; elsewhere to users
/// the <c>viewTelescope</c> gate allows.
/// </summary>
public static class Telescope
{
    internal static Func<HttpContext, Task<bool>>? AuthCallback;

    static TelescopeRecorder Recorder => Facade.Resolve<TelescopeRecorder>();

    /// <summary>Decide who may open the dashboard (replaces the default: Development, or the <c>viewTelescope</c> gate).</summary>
    public static void Auth(Func<HttpContext, Task<bool>> callback) => AuthCallback = callback;

    /// <inheritdoc cref="Auth(Func{HttpContext, Task{bool}})"/>
    public static void Auth(Func<HttpContext, bool> callback) => AuthCallback = c => Task.FromResult(callback(c));

    /// <summary>Record only entries this returns true for, e.g. <c>Telescope.Filter(e =&gt; e.Type != "cache")</c>.</summary>
    public static void Filter(Func<TelescopeEntry, bool> filter) => Recorder.AddFilter(filter);

    /// <summary>Add your own tags to entries, e.g. <c>Telescope.Tag(e =&gt; e.Type == "request" ? ["web"] : [])</c>.</summary>
    public static void Tag(Func<TelescopeEntry, IEnumerable<string>> tagger) => Recorder.AddTagger(tagger);

    /// <summary>Replace these request fields with <c>********</c> (password fields and tokens are hidden already).</summary>
    public static void HideRequestParameters(params string[] names) => Recorder.Hide(Recorder.HiddenParameters, names);

    /// <summary>Replace these request headers with <c>********</c> (Authorization, Cookie, and CSRF headers are hidden already).</summary>
    public static void HideRequestHeaders(params string[] names) => Recorder.Hide(Recorder.HiddenHeaders, names);

    /// <summary>Write the recorded entries now (they are written in the background, about every second).</summary>
    public static Task Flush() => Recorder.Flush();
}

public sealed class TelescopeServiceProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config)
    {
        Publishes(services, new Dictionary<string, string> { ["publish/Telescope.cs.stub"] = "config/Telescope.cs" }, "config", "telescope-config");
        MergeConfig(config, "telescope", new
        {
            path = "telescope",
            ignore_paths = new[] { "telescope*", "horizon*", "pulse*", "_dotblaze/*", "_live/*", "broadcasting*", "favicon.ico" },
            ignore_commands = new[] { "queue:work", "queue:manager", "schedule:work", "pulse:check", "list", "migrate*", "telescope:*", "tinker" },
            // Queries slower than this (milliseconds) are tagged "slow".
            slow_queries = 100,
            // The lowest log level recorded.
            log_level = "Information",
            // Response bodies larger than this (kilobytes) are not stored.
            response_size_limit = 64,
            watchers = new
            {
                requests = true, commands = true, schedule = true, jobs = true, exceptions = true, logs = true, queries = true,
                events = true, mail = true, notifications = true, cache = true, gates = true, http_client = true,
            },
        });
        services.AddSingleton<TelescopeRecorder>();
        services.AddSingleton<ILoggerProvider>(sp => new TelescopeLoggerProvider(sp));
    }

    public override void Boot(WebApplication app)
    {
        var recorder = app.Services.GetRequiredService<TelescopeRecorder>();
        if (recorder.Enabled) recorder.Listen();

        var path = "/" + (app.Configuration["telescope:path"] ?? "telescope").Trim('/');
        Route.Name("telescope.").Prefix(path).Group(() =>
        {
            Route.Get<TelescopeController>("", c => c.Index).Name("index");
            Route.Get<TelescopeController>("/api/status", c => c.Status);
            Route.Get<TelescopeController>("/api/entries", c => c.Entries);
            Route.Get<TelescopeController>("/api/entries/{uuid}", c => c.Show);
            Route.Delete<TelescopeController>("/api/entries", c => c.Clear);
            Route.Post<TelescopeController>("/api/recording", c => c.ToggleRecording);
        });
    }
}

[Migration("2026_11_27_000002_create_telescope_entries_table")]
public sealed class CreateTelescopeEntriesTable : Migration
{
    public override void Up() => Schema.Create("telescope_entries", t =>
    {
        t.Id();
        t.String("uuid", 36).Unique();
        t.String("batch_id", 36).Index();
        t.String("family_hash", 64).Nullable().Index();
        t.String("type", 20);
        t.Text("content");
        t.Text("tags").Nullable();
        t.BigInteger("created_at").Index();
        t.Index("type", "id");
    });

    public override void Down() => Schema.DropIfExists("telescope_entries");
}

public sealed class TelescopePruneCommand : Command
{
    public override string Signature => "telescope:prune {--hours=24 : Keep entries of the last this many hours}";
    public override string Description => "Delete Telescope entries older than --hours (default 24)";

    public override async Task<int> Handle()
    {
        var hours = int.TryParse(Option("hours"), out var h) ? h : 24;
        var before = Date.UtcNow.AddHours(-hours).ToUnixTimeMilliseconds();
        var deleted = await DB.Table("telescope_entries").Where("created_at", "<", before).Delete();
        Info($"{deleted} entries pruned.");
        return 0;
    }
}

public sealed class TelescopeClearCommand : Command
{
    public override string Signature => "telescope:clear";
    public override string Description => "Delete all Telescope entries";

    public override async Task<int> Handle()
    {
        var deleted = await DB.Table("telescope_entries").Delete();
        Info($"{deleted} entries deleted.");
        return 0;
    }
}

/// <summary>Turns framework events into entries and writes them in the background.</summary>
internal sealed class TelescopeRecorder
{
    internal abstract record Operation;
    internal sealed record Insert(TelescopeEntry Entry) : Operation;
    /// <summary>A job's status changed: update its entry (found by the job's uuid), or add one for jobs that were not queued.</summary>
    internal sealed record JobUpdate(string JobUuid, Dictionary<string, object?> Changes, TelescopeEntry IfMissing) : Operation;

    sealed class Batch(bool ignored)
    {
        public string Id { get; } = Guid.NewGuid().ToString();
        public bool Ignored => ignored;
    }

    static readonly AsyncLocal<Batch?> current = new();
    static readonly JsonSerializerOptions Json = new(ModelJson.Options) { MaxDepth = 16 };
    const string PauseKey = "telescope:pause-recording";

    readonly IServiceProvider services;
    readonly IConfiguration config;
    RecordingBuffer<Operation>? buffer;
    ImmutableList<Func<TelescopeEntry, bool>> filters = [];
    ImmutableList<Func<TelescopeEntry, IEnumerable<string>>> taggers = [];
    readonly string[] ignorePaths, ignoreCommands;
    volatile bool paused;
    long pauseCheckedAt;

    internal HashSet<string> HiddenParameters { get; } = new(StringComparer.OrdinalIgnoreCase)
        { "password", "password_confirmation", "current_password", "_token", "__RequestVerificationToken" };
    internal HashSet<string> HiddenHeaders { get; } = new(StringComparer.OrdinalIgnoreCase)
        { "authorization", "cookie", "proxy-authorization", "x-csrf-token", "x-xsrf-token", "RequestVerificationToken" };

    public TelescopeRecorder(IServiceProvider services, IConfiguration config, IHostEnvironment env)
    {
        this.services = services;
        this.config = config;
        Enabled = config.GetValue<bool?>("telescope:enabled") ?? env.IsDevelopment();
        ignorePaths = config.GetSection("telescope:ignore_paths").Get<string[]>() ?? [];
        ignoreCommands = config.GetSection("telescope:ignore_commands").Get<string[]>() ?? [];
    }

    /// <summary>Whether Telescope records anything (<c>telescope.enabled</c>; default: only in Development).</summary>
    public bool Enabled { get; }

    public bool Listening { get; private set; }

    internal void AddFilter(Func<TelescopeEntry, bool> filter) => ImmutableInterlocked.Update(ref filters, f => f.Add(filter));
    internal void AddTagger(Func<TelescopeEntry, IEnumerable<string>> tagger) => ImmutableInterlocked.Update(ref taggers, t => t.Add(tagger));

    internal void Hide(HashSet<string> set, string[] names)
    {
        lock (set) set.UnionWith(names);
    }

    bool Watching(string watcher) => config.GetValue($"telescope:watchers:{watcher}", true);

    public void Listen()
    {
        buffer = new RecordingBuffer<Operation>(services, Write);
        Listening = true;
        var hub = services.GetRequiredService<InstrumentationHub>();
        if (Watching("requests"))
        {
            hub.Listen<RequestStarting>(RequestStarting);
            hub.Listen<RequestHandled>(RequestHandled);
        }
        else hub.Listen<RequestStarting>(e => current.Value = new Batch(Ignored(e.Context.Request.Path)));

        hub.Listen<CommandStarting>(e => current.Value = new Batch(IgnoredCommand(e.Name)));
        if (Watching("commands")) hub.Listen<CommandFinished>(CommandFinished);
        if (Watching("schedule")) hub.Listen<ScheduledTaskFinished>(ScheduledTask);
        hub.Listen<JobProcessing>(JobProcessing);
        if (Watching("jobs"))
        {
            hub.Listen<JobQueued>(JobQueued);
            hub.Listen<JobProcessed>(e => JobStatus(e, "processed", e.Attempt, e.Duration, null));
            hub.Listen<JobReleased>(e => JobStatus(e, "released", e.Attempt, e.Duration, e.Exception));
            hub.Listen<JobFailed>(e => JobStatus(e, "failed", e.Attempt, e.Duration, e.Exception));
        }
        if (Watching("exceptions")) hub.Listen<ExceptionReported>(ExceptionReported);
        if (Watching("queries")) hub.Listen<QueryExecuted>(QueryExecuted);
        if (Watching("events")) hub.Listen<EventDispatched>(EventDispatched);
        if (Watching("mail")) hub.Listen<MailSent>(MailSent);
        if (Watching("notifications")) hub.Listen<NotificationSent>(NotificationSent);
        if (Watching("cache"))
        {
            hub.Listen<CacheHit>(e => Cache("hit", e.Key, e.Store, null));
            hub.Listen<CacheMissed>(e => Cache("missed", e.Key, e.Store, null));
            hub.Listen<CacheKeyWritten>(e => Cache("set", e.Key, e.Store, e.Ttl));
            hub.Listen<CacheKeyForgotten>(e => Cache("forget", e.Key, e.Store, null));
        }
        if (Watching("gates")) hub.Listen<GateEvaluated>(GateEvaluated);
        if (Watching("http_client")) hub.Listen<HttpClientRequestSent>(HttpClientRequestSent);
    }

    public Task Flush() => buffer?.Flush() ?? Task.CompletedTask;

    // ---- recording ----

    /// <summary>False while recording is paused from the dashboard, or inside an ignored request or command.</summary>
    internal bool ShouldRecord()
    {
        if (!Listening || Instrumentation.IsPaused || current.Value?.Ignored == true) return false;
        RefreshPaused();
        return !paused;
    }

    // The dashboard's pause button is stored in the cache, so every process sees it; checked at most every 5 seconds.
    void RefreshPaused()
    {
        var now = Environment.TickCount64;
        if (now - Interlocked.Read(ref pauseCheckedAt) < 5000) return;
        Interlocked.Exchange(ref pauseCheckedAt, now);
        _ = Task.Run(async () =>
        {
            try
            {
                await ServiceScope.Run(services, async () =>
                {
                    using (Instrumentation.Pause()) paused = await DotBlaze.Cache.Has(PauseKey);
                });
            }
            catch (Exception) { /* keep the last known state */ }
        });
    }

    internal async Task<bool> SetPaused(bool value)
    {
        using (Instrumentation.Pause())
        {
            if (value) await DotBlaze.Cache.Forever(PauseKey, true);
            else await DotBlaze.Cache.Forget(PauseKey);
        }
        paused = value;
        Interlocked.Exchange(ref pauseCheckedAt, Environment.TickCount64);
        return value;
    }

    internal bool Paused
    {
        get { RefreshPaused(); return paused; }
    }

    internal void Record(TelescopeEntry entry)
    {
        if (!ShouldRecord() || !Prepare(entry)) return;
        buffer?.Add(new Insert(entry));
    }

    bool Prepare(TelescopeEntry entry)
    {
        entry.BatchId = current.Value?.Id ?? Guid.NewGuid().ToString();
        foreach (var tagger in taggers)
        {
            try { entry.Tags.AddRange(tagger(entry)); }
            catch (Exception) { /* a broken tagger must not break the app */ }
        }
        foreach (var filter in filters)
        {
            try { if (!filter(entry)) return false; }
            catch (Exception) { return false; }
        }
        return true;
    }

    TelescopeEntry Entry(string type, Dictionary<string, object?> content, params string[] tags)
    {
        var entry = new TelescopeEntry(type, content);
        entry.Tags.AddRange(tags.Where(t => t.Length > 0));
        return entry;
    }

    static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..32].ToLowerInvariant();

    bool Ignored(PathString path)
    {
        var value = path.Value?.TrimStart('/') ?? "";
        return ignorePaths.Any(p => Matches(p.TrimStart('/'), value));
    }

    bool IgnoredCommand(string name) => ignoreCommands.Any(p => Matches(p, name));

    static bool Matches(string pattern, string value) => pattern.EndsWith('*')
        ? value.StartsWith(pattern[..^1], StringComparison.OrdinalIgnoreCase)
        : string.Equals(pattern, value, StringComparison.OrdinalIgnoreCase);

    // ---- watchers ----

    sealed class CaptureFeature(Stream original, CaptureStream capture)
    {
        public Stream Original => original;
        public CaptureStream Capture => capture;
    }

    void RequestStarting(RequestStarting e)
    {
        var ignored = Ignored(e.Context.Request.Path);
        current.Value = new Batch(ignored);
        if (ignored || !ShouldRecord()) return;
        // Keep a copy of the first bytes of the response, for the entry.
        var limit = config.GetValue("telescope:response_size_limit", 64) * 1024;
        var capture = new CaptureStream(e.Context.Response.Body, limit);
        e.Context.Features.Set(new CaptureFeature(e.Context.Response.Body, capture));
        e.Context.Response.Body = capture;
    }

    void RequestHandled(RequestHandled e)
    {
        var context = e.Context;
        var capture = context.Features.Get<CaptureFeature>();
        if (capture is not null)
        {
            context.Response.Body = capture.Original;
            context.Features.Set<CaptureFeature?>(null);
        }
        if (!ShouldRecord()) return;

        var request = context.Request;
        var user = User(context.RequestServices);
        var endpoint = context.GetEndpoint();
        var content = new Dictionary<string, object?>
        {
            ["ip"] = context.Connection.RemoteIpAddress?.ToString(),
            ["uri"] = request.Path + request.QueryString,
            ["method"] = request.Method,
            ["controller_action"] = endpoint?.DisplayName,
            ["middleware"] = endpoint?.Metadata.GetMetadata<RouteMiddlewareMetadata>()?.Middleware.Select(m => m.Parameters.Length > 0 ? $"{m.Alias}:{string.Join(',', m.Parameters)}" : m.Alias).ToList(),
            ["headers"] = Headers(request.Headers, HiddenHeaders),
            ["payload"] = Payload(request),
            ["response_status"] = context.Response.StatusCode,
            ["response_headers"] = Headers(context.Response.Headers, ["set-cookie"]),
            ["response"] = capture is null ? null : Response(context.Response, capture.Capture),
            ["duration"] = Math.Round(e.Duration.TotalMilliseconds),
            ["memory"] = Math.Round(Environment.WorkingSet / 1024d / 1024d, 1),
            ["hostname"] = Environment.MachineName,
            ["user"] = user,
        };
        if (e.Exception is not null) content["exception"] = e.Exception.GetType().Name + ": " + e.Exception.Message;
        var entry = Entry("request", content, user is not null ? $"Auth:{user["id"]}" : "", context.Response.StatusCode >= 500 ? "failed" : "");
        Record(entry);
    }

    static Dictionary<string, object?>? User(IServiceProvider services)
    {
        try
        {
            if (services.GetService<AuthManager>()?.User is not { } user) return null;
            var type = user.GetType();
            return new()
            {
                ["id"] = user.GetAuthIdentifier(),
                ["name"] = type.GetProperty("Name")?.GetValue(user),
                ["email"] = type.GetProperty("Email")?.GetValue(user),
            };
        }
        catch (Exception) { return null; }
    }

    static Dictionary<string, string> Headers(IHeaderDictionary headers, IEnumerable<string> hidden)
    {
        var set = hidden as HashSet<string> ?? new HashSet<string>(hidden, StringComparer.OrdinalIgnoreCase);
        lock (set) return headers.ToDictionary(h => h.Key.ToLowerInvariant(), h => set.Contains(h.Key) ? "********" : h.Value.ToString());
    }

    object? Payload(HttpRequest request)
    {
        try
        {
            // Only a form the app already read: reading it here would buffer an unread upload.
            if (request.HttpContext.Features.Get<Microsoft.AspNetCore.Http.Features.IFormFeature>()?.Form is { } form)
            {
                lock (HiddenParameters)
                    return form.ToDictionary(f => f.Key, f => (object?)(HiddenParameter(f.Key) ? "********" : f.Value.ToString()));
            }
            if (request.ContentType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true && request.Body.CanSeek && request.Body.Length <= 64 * 1024)
            {
                request.Body.Position = 0;
                var text = new StreamReader(request.Body, leaveOpen: true).ReadToEnd();
                request.Body.Position = 0;
                return HideJson(JsonSerializer.Deserialize<JsonElement>(text));
            }
        }
        catch (Exception) { /* unreadable body */ }
        return null;
    }

    bool HiddenParameter(string name) => HiddenParameters.Any(hidden =>
        DotBlaze.Support.Naming.Normalize(hidden) == DotBlaze.Support.Naming.Normalize(name)
        || name.Split('.', '[', ']').Any(part => DotBlaze.Support.Naming.Normalize(part) == DotBlaze.Support.Naming.Normalize(hidden)));

    object? HideJson(JsonElement element)
    {
        lock (HiddenParameters)
            return element.ValueKind switch
            {
                JsonValueKind.Object => element.EnumerateObject().ToDictionary(p => p.Name, p => HiddenParameter(p.Name) ? "********" : HideJson(p.Value)),
                JsonValueKind.Array => element.EnumerateArray().Select(HideJson).ToArray(),
                _ => element.Clone(),
            };
    }

    static object? Response(Microsoft.AspNetCore.Http.HttpResponse response, CaptureStream capture)
    {
        if (capture.Truncated) return "Purged By Telescope (too large)";
        var type = response.ContentType ?? "";
        var text = Encoding.UTF8.GetString(capture.Bytes);
        if (type.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            try { return JsonSerializer.Deserialize<JsonElement>(text); }
            catch (JsonException) { return text; }
        }
        if (type.StartsWith("text/html", StringComparison.OrdinalIgnoreCase)) return new Dictionary<string, object?> { ["html"] = text };
        if (type.StartsWith("text/", StringComparison.OrdinalIgnoreCase)) return text;
        if (capture.Bytes.Length == 0) return response.StatusCode is >= 300 and < 400 ? $"Redirected to {response.Headers.Location}" : "Empty Response";
        return $"{type} ({capture.Bytes.Length} bytes)";
    }

    void CommandFinished(CommandFinished e)
    {
        if (IgnoredCommand(e.Name)) return;
        Record(Entry("command", new()
        {
            ["command"] = e.Name,
            ["arguments"] = e.Arguments,
            ["exit_code"] = e.ExitCode,
            ["duration"] = Math.Round(e.Duration.TotalMilliseconds),
        }, e.ExitCode != 0 ? "failed" : ""));
    }

    void ScheduledTask(ScheduledTaskFinished e) => Record(Entry("schedule", new()
    {
        ["description"] = e.Task,
        ["expression"] = e.Expression,
        ["duration"] = Math.Round(e.Duration.TotalMilliseconds),
        ["exception"] = e.Exception?.Message,
    }, e.Exception is not null ? "failed" : ""));

    static object? JobData(string payload)
    {
        try { return JsonSerializer.Deserialize<JsonElement>(payload).GetProperty("data"); }
        catch (Exception) { return null; }
    }

    void JobQueued(JobQueued e)
    {
        var entry = Entry("job", new()
        {
            ["status"] = "pending",
            ["name"] = e.Name,
            ["connection"] = e.Connection,
            ["queue"] = e.Queue,
            ["data"] = JobData(e.Payload),
            ["delay"] = e.Delay?.TotalSeconds,
            ["job_uuid"] = e.Uuid,
        });
        entry.FamilyHash = e.Uuid;
        Record(entry);
    }

    void JobProcessing(JobProcessing e)
    {
        // The job's own queries, logs, ... form a batch of their own.
        current.Value = new Batch(false);
        if (!Watching("jobs") || !ShouldRecord()) return;
        Update(e, new() { ["status"] = "processing", ["attempt"] = e.Attempt, ["processing_batch"] = current.Value.Id });
    }

    void JobStatus(JobEvent e, string status, int attempt, TimeSpan duration, Exception? exception)
    {
        if (!ShouldRecord()) return;
        var changes = new Dictionary<string, object?>
        {
            ["status"] = status,
            ["attempt"] = attempt,
            ["duration"] = Math.Round(duration.TotalMilliseconds),
            ["processing_batch"] = current.Value?.Id,
        };
        if (exception is not null) changes["exception"] = new Dictionary<string, object?> { ["class"] = exception.GetType().FullName, ["message"] = exception.Message, ["trace"] = exception.ToString() };
        Update(e, changes, status == "failed" ? "failed" : "");
    }

    void Update(JobEvent e, Dictionary<string, object?> changes, string tag = "")
    {
        var content = new Dictionary<string, object?>
        {
            ["name"] = e.Name, ["connection"] = e.Connection, ["queue"] = e.Queue, ["data"] = JobData(e.Payload), ["job_uuid"] = e.Uuid,
        };
        foreach (var (k, v) in changes) content[k] = v;
        var entry = Entry("job", content, tag);
        entry.FamilyHash = e.Uuid;
        if (!Prepare(entry)) return;
        buffer?.Add(new JobUpdate(e.Uuid, changes, entry));
    }

    void ExceptionReported(ExceptionReported e)
    {
        var exception = e.Exception;
        var frame = new StackTrace(exception, true).GetFrames().FirstOrDefault(f => f.GetFileName() is not null);
        var location = frame is not null ? $"{frame.GetFileName()}:{frame.GetFileLineNumber()}" : exception.TargetSite?.ToString();
        var entry = Entry("exception", new()
        {
            ["class"] = exception.GetType().FullName,
            ["message"] = exception.Message,
            ["file"] = frame?.GetFileName(),
            ["line"] = frame?.GetFileLineNumber(),
            ["level"] = e.Level.ToString(),
            ["trace"] = exception.ToString(),
        });
        entry.FamilyHash = Hash(exception.GetType().FullName + "|" + location);
        Record(entry);
    }

    void QueryExecuted(QueryExecuted e)
    {
        var slow = e.Duration.TotalMilliseconds >= config.GetValue("telescope:slow_queries", 100);
        var entry = Entry("query", new()
        {
            ["connection"] = e.Connection,
            ["bindings"] = e.Bindings.ToDictionary(b => b.Key, b => Simple(b.Value)),
            ["sql"] = e.Sql,
            ["time"] = Math.Round(e.Duration.TotalMilliseconds, 2),
            ["slow"] = slow,
        }, slow ? "slow" : "");
        entry.FamilyHash = Hash(e.Sql);
        Record(entry);
    }

    static object? Simple(object? value) => value switch
    {
        null or string or bool or int or long or short or byte or double or float or decimal => value,
        DateTime or DateTimeOffset or Guid or DateOnly or TimeOnly => value.ToString(),
        byte[] bytes => $"<{bytes.Length} bytes>",
        _ => value.ToString(),
    };

    static object? Serialize(object value)
    {
        try { return JsonSerializer.SerializeToElement(value, value.GetType(), Json); }
        catch (Exception) { return value.ToString(); }
    }

    void EventDispatched(EventDispatched e) => Record(Entry("event", new()
    {
        ["name"] = e.Event.GetType().FullName,
        ["payload"] = Serialize(e.Event),
        ["broadcast"] = e.Event is IShouldBroadcast,
    }));

    void MailSent(MailSent e)
    {
        var m = e.Message;
        static List<string> List(MimeKit.InternetAddressList list) => [.. list.Mailboxes.Select(a => a.Name is { Length: > 0 } ? $"{a.Name} <{a.Address}>" : a.Address)];
        var to = List(m.To);
        Record(Entry("mail", new()
        {
            ["mailable"] = e.Mailable?.FullName,
            ["mailer"] = e.Mailer,
            ["subject"] = m.Subject,
            ["from"] = List(m.From),
            ["to"] = to,
            ["cc"] = List(m.Cc),
            ["bcc"] = List(m.Bcc),
            ["reply_to"] = List(m.ReplyTo),
            ["html"] = m.HtmlBody,
            ["text"] = m.TextBody,
        }, [.. m.To.Mailboxes.Select(a => a.Address)]));
    }

    void NotificationSent(NotificationSent e)
    {
        string notifiable;
        try { notifiable = e.Notifiable is AnonymousNotifiable ? "Anonymous" : string.Join(':', Notifiables.Morph(e.Notifiable).Type, Notifiables.Morph(e.Notifiable).Id); }
        catch (Exception) { notifiable = e.Notifiable.GetType().Name; }
        Record(Entry("notification", new()
        {
            ["notification"] = e.Notification.GetType().FullName,
            ["notifiable"] = notifiable,
            ["channel"] = e.Channel,
            ["queued"] = e.Notification is IShouldQueue,
        }, notifiable));
    }

    void Cache(string type, string key, string store, TimeSpan? ttl)
    {
        if (key.StartsWith("telescope:", StringComparison.Ordinal) || key.StartsWith("queue-manager:", StringComparison.Ordinal) || key.StartsWith("presence:", StringComparison.Ordinal)) return;
        Record(Entry("cache", new()
        {
            ["type"] = type,
            ["key"] = key,
            ["store"] = store,
            ["expiration"] = ttl?.TotalSeconds,
        }));
    }

    void GateEvaluated(GateEvaluated e)
    {
        object? id = null;
        try { id = (e.User as IAuthenticatable)?.GetAuthIdentifier(); } catch (Exception) { }
        Record(Entry("gate", new()
        {
            ["ability"] = e.Ability,
            ["result"] = e.Allowed ? "allowed" : "denied",
            ["user"] = id,
            ["arguments"] = e.Arguments.Select(Describe).ToList(),
        }, id is not null ? $"Auth:{id}" : ""));
    }

    static string Describe(object? value) => value switch
    {
        null => "null",
        Type type => type.Name,
        string s => s,
        _ when value.GetType().GetProperty("Id") is { } key => $"{value.GetType().Name}:{key.GetValue(value)}",
        _ => value.ToString() ?? value.GetType().Name,
    };

    void HttpClientRequestSent(HttpClientRequestSent e)
    {
        var request = e.Request;
        var headers = request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
            .ToDictionary(h => h.Key.ToLowerInvariant(), h => HiddenHeaders.Contains(h.Key) ? "********" : string.Join(", ", h.Value));
        object? body = null;
        if (e.ResponseBody is { } text)
        {
            if (text.Length > config.GetValue("telescope:response_size_limit", 64) * 1024) body = "Purged By Telescope (too large)";
            else
            {
                try { body = JsonSerializer.Deserialize<JsonElement>(text); }
                catch (JsonException) { body = text; }
            }
        }
        object? payload = null;
        if (e.RequestBody is { } sent)
        {
            try { payload = HideJson(JsonSerializer.Deserialize<JsonElement>(sent)); }
            catch (JsonException) { payload = sent; }
        }
        Record(Entry("http-client", new()
        {
            ["method"] = request.Method.Method,
            ["uri"] = request.RequestUri?.ToString(),
            ["headers"] = headers,
            ["payload"] = payload,
            ["response_status"] = e.Response is null ? null : (int)e.Response.StatusCode,
            ["response_headers"] = e.Response?.Headers.Concat(e.Response.Content.Headers).ToDictionary(h => h.Key.ToLowerInvariant(), h => string.Join(", ", h.Value)),
            ["response"] = body,
            ["duration"] = Math.Round(e.Duration.TotalMilliseconds),
            ["error"] = e.Exception?.Message,
        }, e.Exception is not null || (e.Response is { } r && (int)r.StatusCode >= 500) ? "failed" : ""));
    }

    internal void Log(string category, LogLevel level, string message, Exception? exception, IReadOnlyList<KeyValuePair<string, object?>>? state)
    {
        if (!ShouldRecord() || !Watching("logs")) return;
        var context = state?.Where(p => p.Key != "{OriginalFormat}").ToDictionary(p => p.Key, p => Simple(p.Value));
        Record(Entry("log", new()
        {
            ["level"] = level.ToString().ToLowerInvariant(),
            ["category"] = category,
            ["message"] = message,
            ["context"] = context is { Count: > 0 } ? context : null,
            ["exception"] = exception?.ToString(),
        }));
    }

    internal LogLevel MinimumLogLevel => Enum.TryParse<LogLevel>(config["telescope:log_level"], true, out var level) ? level : LogLevel.Information;

    // ---- storage ----

    static string Tags(IEnumerable<string> tags)
    {
        var list = tags.Distinct().ToList();
        return list.Count == 0 ? "" : "|" + string.Join('|', list) + "|";
    }

    static Dictionary<string, object?> Row(TelescopeEntry e) => new()
    {
        ["uuid"] = e.Uuid,
        ["batch_id"] = e.BatchId,
        ["family_hash"] = e.FamilyHash,
        ["type"] = e.Type,
        ["content"] = JsonSerializer.Serialize(e.Content, Json),
        ["tags"] = Tags(e.Tags),
        ["created_at"] = e.CreatedAt,
    };

    async Task Write(IReadOnlyList<Operation> operations)
    {
        var inserts = new List<Dictionary<string, object?>>();
        async Task InsertPending()
        {
            // At most 200 rows (1,400 parameters) per statement: SQL Server allows 2,100.
            foreach (var chunk in inserts.Chunk(200)) await DB.Table("telescope_entries").Insert(chunk.ToList());
            inserts.Clear();
        }

        foreach (var operation in operations)
        {
            switch (operation)
            {
                case Insert insert:
                    inserts.Add(Row(insert.Entry));
                    break;
                case JobUpdate update:
                    await InsertPending();
                    var existing = await DB.Table("telescope_entries").Where("type", "job").Where("family_hash", update.JobUuid).OrderByDesc("id").First();
                    if (existing is null)
                    {
                        await DB.Table("telescope_entries").Insert(Row(update.IfMissing));
                        break;
                    }
                    var content = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>((string)existing["content"]!)!
                        .ToDictionary(kv => kv.Key, kv => (object?)kv.Value);
                    foreach (var (key, value) in update.Changes) content[key] = value;
                    var tags = ((string?)existing["tags"] ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries).Concat(update.IfMissing.Tags);
                    await DB.Table("telescope_entries").Where("id", existing["id"]).Update(new Dictionary<string, object?>
                    {
                        ["content"] = JsonSerializer.Serialize(content, Json),
                        ["tags"] = Tags(tags),
                    });
                    break;
            }
        }
        await InsertPending();
    }
}

/// <summary>Copies the first bytes written to the response (up to a limit) while passing everything through.</summary>
internal sealed class CaptureStream(Stream inner, int limit) : Stream
{
    readonly MemoryStream copy = new();

    public byte[] Bytes => copy.ToArray();
    public bool Truncated { get; private set; }

    void Keep(ReadOnlySpan<byte> data)
    {
        if (Truncated) return;
        if (copy.Length + data.Length > limit) { Truncated = true; copy.SetLength(0); return; }
        copy.Write(data);
    }

    public override void Write(byte[] buffer, int offset, int count) { Keep(buffer.AsSpan(offset, count)); inner.Write(buffer, offset, count); }
    public override void Write(ReadOnlySpan<byte> buffer) { Keep(buffer); inner.Write(buffer); }
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        Keep(buffer.AsSpan(offset, count));
        return inner.WriteAsync(buffer, offset, count, cancellationToken);
    }
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Keep(buffer.Span);
        return inner.WriteAsync(buffer, cancellationToken);
    }
    public override void Flush() => inner.Flush();
    public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}

/// <summary>The "logs" watcher: application log entries at <c>telescope.log_level</c> or above.</summary>
internal sealed class TelescopeLoggerProvider(IServiceProvider services) : ILoggerProvider
{
    TelescopeRecorder? recorder;
    TelescopeRecorder Recorder => recorder ??= services.GetRequiredService<TelescopeRecorder>();

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);
    public void Dispose() { }

    sealed class Logger(TelescopeLoggerProvider provider, string category) : ILogger
    {
        // Framework noise (ASP.NET Core, EF Core) only from Warning up; never the recorders' own messages.
        readonly bool framework = category.StartsWith("Microsoft.", StringComparison.Ordinal) || category.StartsWith("System.", StringComparison.Ordinal);
        readonly bool own = category.StartsWith("DotBlaze.Recording", StringComparison.Ordinal) || category.StartsWith("DotBlaze.Telescope", StringComparison.Ordinal);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel)
        {
            if (own || logLevel == LogLevel.None || Instrumentation.IsPaused) return false;
            var recorder = provider.Recorder;
            return recorder.Listening && logLevel >= (framework ? LogLevel.Warning : recorder.MinimumLogLevel);
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            provider.Recorder.Log(category, logLevel, formatter(state, exception), exception, state as IReadOnlyList<KeyValuePair<string, object?>>);
        }
    }
}
