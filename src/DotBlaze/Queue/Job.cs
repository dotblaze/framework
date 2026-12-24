using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace DotBlaze;

/// <summary>Marker: the job / listener / notification runs through the queue.</summary>
public interface IShouldQueue;

/// <summary>
/// Only one copy of this job (per <see cref="Job.UniqueId"/>) may be on the queue at a time: dispatching it again while
/// one is waiting or running does nothing. The lock is a cache lock, released when the job finishes or fails for good.
/// </summary>
public interface IShouldBeUnique;

/// <summary>Like <see cref="IShouldBeUnique"/>, but the lock is released as soon as the job starts running.</summary>
public interface IShouldBeUniqueUntilProcessing : IShouldBeUnique;

/// <summary>
/// The job's data is encrypted with the application key while it is on the queue and in <c>failed_jobs</c>. Also works on a
/// queued listener, mailable, or notification. The class name, chain, and <see cref="Context"/> data stay readable.
/// </summary>
public interface IShouldBeEncrypted;

/// <summary>
/// Job. Payload = public properties with a setter/init (serialized to JSON).
/// Models inside the payload are stored as ids and re-fetched when run (like SerializesModels).
/// Services are obtained through facades or <see cref="Service{TService}"/>.
/// </summary>
public abstract class Job
{
    public virtual int Tries => 1;
    /// <summary>Delay (seconds) before the 1st, 2nd, etc. retry. The last value is used for the rest.</summary>
    public virtual int[] Backoff => [0];

    /// <summary>
    /// Maximum run time per attempt (null = no limit). When it passes, <see cref="Cancellation"/> is cancelled
    /// and the attempt counts as failed. A job that ignores the token stops the `queue:work` process
    /// (like Laravel); the process supervisor starts a new worker. Must be shorter than the queue's retry_after.
    /// </summary>
    public virtual TimeSpan? Timeout => null;

    /// <summary>Which attempt this is (1 = first). Set by the worker.</summary>
    public int Attempts { get; internal set; } = 1;

    /// <summary>Cancelled when <see cref="Timeout"/> passes. Pass it to async calls (EF, files, delays); the Http facade uses it automatically.</summary>
    public CancellationToken Cancellation { get; internal set; }

    // The running job's token, so framework calls (e.g. the Http client) can honour it without being passed it.
    static readonly AsyncLocal<CancellationToken> current = new();
    internal static CancellationToken CurrentCancellation => current.Value;
    internal static void SetCurrentCancellation(CancellationToken token) => current.Value = token;

    public abstract Task Handle();
    public virtual Task Failed(Exception exception) => Task.CompletedTask;

    /// <summary>Middleware the job runs through, e.g. <c>[new RateLimited("backups", 1, 3600), new WithoutOverlapping(UserId)]</c>.</summary>
    public virtual IEnumerable<IJobMiddleware> Middleware() => [];

    /// <summary>Push the job only after the current database transaction commits (also <c>.AfterCommit()</c> or the connection's <c>after_commit</c>).</summary>
    public virtual bool AfterCommit => false;

    /// <summary>For <see cref="IShouldBeUnique"/> jobs: what makes two dispatches "the same" (default: the job type alone).</summary>
    public virtual string UniqueId => "";

    /// <summary>For <see cref="IShouldBeUnique"/> jobs: the longest the lock is held, in seconds (default one day).</summary>
    public virtual int UniqueFor => 86400;

    /// <summary>
    /// Stop this attempt and put the job back on the queue, to run again after <paramref name="delaySeconds"/>
    /// (counts as an attempt, like Laravel's <c>release()</c>). Not a failure.
    /// </summary>
    protected void Release(int delaySeconds = 0) => throw new JobReleasedException(delaySeconds);

    /// <summary>The batch this job belongs to (or whose callback it is), with its progress; null outside a batch.</summary>
    protected Task<Batch?> Batch() => Meta.BatchId is { } id ? Bus.FindBatch(id) : Task.FromResult<Batch?>(null);

    /// <summary>True when the job's batch was cancelled (e.g. another job of it failed); such jobs usually return early.</summary>
    protected async Task<bool> BatchCancelled() => (await Batch())?.Cancelled == true;

    protected static TService Service<TService>() where TService : notnull => ServiceScope.Current.GetRequiredService<TService>();

    public PendingDispatch Dispatch() => new(this);

    /// <summary>Queue data that travels with the job (chain, batch, unique lock, after-commit), not part of its payload.</summary>
    internal JobMeta Meta { get; set; } = new();

    // Whether the job sets its own Tries/Backoff/Timeout. When it does not, the worker's defaults
    // (queue:work --tries/--backoff/--timeout, or the queue:manager supervisor's) apply.
    internal virtual bool DeclaresTries => Declares(GetType(), nameof(Tries), typeof(Job));
    internal virtual bool DeclaresBackoff => Declares(GetType(), nameof(Backoff), typeof(Job));
    internal virtual bool DeclaresTimeout => Declares(GetType(), nameof(Timeout), typeof(Job));

    // Wrapper jobs (a queued listener, mailable, or notification) answer for the class they wrap.
    internal virtual bool Encrypted => this is IShouldBeEncrypted;
    internal virtual Type RoutedType => GetType();
    internal static bool IsEncrypted(string type) => Type.GetType(type) is { } t && t.IsAssignableTo(typeof(IShouldBeEncrypted));

    static readonly System.Collections.Concurrent.ConcurrentDictionary<(Type, string), bool> declared = new();

    /// <summary>True when <paramref name="type"/> overrides <paramref name="property"/> of <paramref name="baseType"/> (a type or an open generic).</summary>
    internal static bool Declares(Type type, string property, Type baseType) => declared.GetOrAdd((type, property), key =>
    {
        for (var t = key.Item1; t is not null; t = t.BaseType)
        {
            if (t == baseType || (t.IsGenericType && t.GetGenericTypeDefinition() == baseType)) return false;
            var p = t.GetProperty(key.Item2, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly);
            if (p is not null) return true;
        }
        return false;
    });
}

internal sealed record JobMeta
{
    public List<string>? Chain { get; set; }
    public string? ChainQueue { get; set; }
    public string? ChainConnection { get; set; }
    public string? ChainCatch { get; set; }
    public string? BatchId { get; set; }
    public bool BatchCallback { get; set; }
    public string? UniqueKey { get; set; }
    public string? UniqueOwner { get; set; }
    public bool? AfterCommit { get; set; }
    /// <summary>The locale when the job was dispatched; the job runs in it.</summary>
    public string? Locale { get; set; }
    public Dictionary<string, JsonElement>? Context { get; set; }
}

/// <summary>Thrown by <see cref="Job.Release"/>: the worker puts the job back instead of failing it.</summary>
public sealed class JobReleasedException(int delaySeconds) : Exception($"The job was released back onto the queue ({delaySeconds}s).")
{
    public int DelaySeconds => delaySeconds;
}

public sealed class PendingDispatch(Job job)
{
    string? queue, connection;
    TimeSpan? delay;

    /// <summary>The job being dispatched, for packages that extend pending dispatches.</summary>
    public Job Job => job;

    public PendingDispatch OnQueue(string name) { queue = name; return this; }
    public PendingDispatch OnConnection(string name) { connection = name; return this; }
    public PendingDispatch Delay(TimeSpan by) { delay = by; return this; }
    /// <summary>Push only after the current database transaction commits (dropped if it rolls back).</summary>
    public PendingDispatch AfterCommit() { job.Meta.AfterCommit = true; return this; }
    /// <summary>Push right away even if the connection is configured with <c>after_commit</c>.</summary>
    public PendingDispatch BeforeCommit() { job.Meta.AfterCommit = false; return this; }

    public TaskAwaiter GetAwaiter() => Send().GetAwaiter();

    // A job without IShouldQueue runs immediately (through its middleware), like Laravel's dispatch().
    async Task Send()
    {
        if (job is IShouldQueue) { await Queue.Push(job, queue, delay, connection); return; }
        try { await JobRunner.Execute(job); }
        catch (JobReleasedException) { }   // nothing to release to
    }
}

public interface IQueue
{
    Task Push(Job job, string? queue = null, TimeSpan? delay = null, string? connection = null);
}

public static class Queue
{
    public static Task Push(Job job, string? queue = null, TimeSpan? delay = null, string? connection = null)
    {
        var route = Facade.Resolve<QueueRoutes>().For(job.RoutedType);
        return Facade.Resolve<IQueue>().Push(job, queue ?? route.Queue, delay, connection ?? route.Connection);
    }

    /// <summary>
    /// The default queue and connection of a job class, or of every job that extends a class or implements an interface:
    /// <c>Queue.Route&lt;ProcessPodcast>(queue: "podcasts", connection: "redis")</c>. Also for queued listeners, mailables, and
    /// notifications. A queue or connection given at dispatch wins. Call it in a provider's <c>Boot</c>.
    /// </summary>
    public static void Route<T>(string? queue = null, string? connection = null) => Facade.Resolve<QueueRoutes>().Add(typeof(T), queue, connection);

    public static Task Later(TimeSpan delay, Job job, string? queue = null) => Push(job, queue, delay);

    static (string Connection, string Queue) Target(string? queue, string? connection)
    {
        var config = ServiceScope.Current.GetRequiredService<IConfiguration>();
        connection ??= config["queue:default"] ?? "sync";
        return (connection, queue ?? config[$"queue:connections:{connection}:queue"] ?? "default");
    }

    /// <summary>Workers finish their current job and take no new ones from the queue, until <see cref="Resume"/> or for <paramref name="duration"/>.</summary>
    public static Task Pause(string? queue = null, string? connection = null, TimeSpan? duration = null)
    {
        var target = Target(queue, connection);
        return QueueControl.Pause(target.Connection, target.Queue, duration);
    }

    /// <summary>Undo <see cref="Pause"/> (not <c>queue:pause --all</c>).</summary>
    public static Task Resume(string? queue = null, string? connection = null)
    {
        var target = Target(queue, connection);
        return QueueControl.Resume(target.Connection, target.Queue);
    }

    public static Task<bool> IsPaused(string? queue = null, string? connection = null)
    {
        var target = Target(queue, connection);
        return QueueControl.IsPaused(target.Connection, target.Queue);
    }

    public static QueueFake Fake()
    {
        var fake = new QueueFake();
        Facade.Swap<IQueue>(fake);
        return fake;
    }
}

public sealed record PushedJob(Job Job, string? Queue, TimeSpan? Delay);

public sealed class QueueFake : IQueue
{
    readonly List<PushedJob> pushed = [];

    public IReadOnlyList<PushedJob> All { get { lock (pushed) return [.. pushed]; } }
    public IEnumerable<TJob> Pushed<TJob>() where TJob : Job => All.Select(p => p.Job).OfType<TJob>();

    public Task Push(Job job, string? queue = null, TimeSpan? delay = null, string? connection = null)
    {
        lock (pushed) pushed.Add(new PushedJob(job, queue, delay));
        return Task.CompletedTask;
    }

    public void AssertPushed<TJob>(Func<TJob, bool>? predicate = null) where TJob : Job
    {
        if (!Pushed<TJob>().Any(j => predicate?.Invoke(j) ?? true))
            throw new InvalidOperationException($"Job {typeof(TJob).Name} was not pushed.");
    }

    public void AssertPushedOn<TJob>(string queue, Func<TJob, bool>? predicate = null) where TJob : Job
    {
        if (!All.Any(p => p.Job is TJob j && p.Queue == queue && (predicate?.Invoke(j) ?? true)))
            throw new InvalidOperationException($"Job {typeof(TJob).Name} was not pushed to queue '{queue}'.");
    }

    public void AssertNotPushed<TJob>(Func<TJob, bool>? predicate = null) where TJob : Job
    {
        if (Pushed<TJob>().Any(j => predicate?.Invoke(j) ?? true))
            throw new InvalidOperationException($"Job {typeof(TJob).Name} was not expected, but was pushed.");
    }

    public void AssertNothingPushed()
    {
        if (All.Count > 0) throw new InvalidOperationException($"Expected no jobs, but {All.Count} were pushed.");
    }
}

/// <summary>Job payload: a JSON envelope holding the type, attempt limit, and job data.</summary>
internal static class JobSerializer
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new ModelReferenceConverterFactory() },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver().WithAddedModifier(OnlyPayload),
    };

    /// <summary>MaxTries/Backoff are null when the job does not set them: the worker's defaults apply.</summary>
    internal sealed record Envelope(string Uuid, string DisplayName, string Job, int? MaxTries, int[]? Backoff, JsonElement Data)
    {
        public JobMeta? Meta { get; init; }
        /// <summary>Data is a string encrypted with Crypt.</summary>
        public bool Encrypted { get; init; }
    }

    internal static string Serialize(Job job, Dictionary<string, JsonElement>? context = null)
    {
        var metadata = job.Meta with { Context = context ?? Context.Snapshot() };
        return JsonSerializer.Serialize(new Envelope(
        Guid.NewGuid().ToString(), job.GetType().Name, job.GetType().AssemblyQualifiedName!,
        job.DeclaresTries ? Math.Max(1, job.Tries) : null,
        job.DeclaresBackoff ? (job.Backoff.Length > 0 ? job.Backoff : [0]) : null,
        job.Encrypted
            ? JsonSerializer.SerializeToElement(Crypt.Encrypt(JsonSerializer.Serialize(job, job.GetType(), Options)))
            : JsonSerializer.SerializeToElement(job, job.GetType(), Options)) { Meta = metadata, Encrypted = job.Encrypted }, Options);
    }

    internal static Envelope Read(string payload) => JsonSerializer.Deserialize<Envelope>(payload, Options)!;

    /// <summary>Needs an active scope: models in the payload are re-fetched from the database.</summary>
    internal static Job Restore(Envelope envelope, int attempts)
    {
        var type = Type.GetType(envelope.Job, throwOnError: true)!;
        var job = (Job)(envelope.Encrypted
            ? JsonSerializer.Deserialize(Crypt.Decrypt<string>(envelope.Data.GetString()!)!, type, Options)
            : envelope.Data.Deserialize(type, Options))!;
        job.Attempts = attempts;
        job.Meta = envelope.Meta ?? new();
        return job;
    }

    // Only settable properties become payload (not Tries/Backoff/Attempts).
    static void OnlyPayload(JsonTypeInfo info)
    {
        if (info.Kind != JsonTypeInfoKind.Object || !typeof(Job).IsAssignableFrom(info.Type)) return;
        for (var i = info.Properties.Count - 1; i >= 0; i--)
            if (info.Properties[i].Set is null || info.Properties[i].Name == "attempts") info.Properties.RemoveAt(i);
    }
}

internal sealed class ModelReferenceConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type type) => ModelJson.IsModel(type);

    public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(ModelReferenceConverter<>).MakeGenericType(type))!;
}

internal sealed class ModelReferenceConverter<T> : JsonConverter<T> where T : Model<T>, new()
{
    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WritePropertyName("id");
        JsonSerializer.Serialize(writer, value.GetKey(), options);
        writer.WriteEndObject();
    }

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var id = JsonElement.ParseValue(ref reader).GetProperty("id");
        object key = id.ValueKind == JsonValueKind.Number ? id.GetInt64() : id.ToString();
        // Like Laravel: soft-deleted models are still restored; deleted ones make the job fail.
        // shortcut: sync-over-async because JsonConverter is not async, safe in the worker (no SynchronizationContext).
        return Model<T>.WithTrashed().FindOrFail(key).GetAwaiter().GetResult();
    }
}
