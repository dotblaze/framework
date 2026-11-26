using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace DotBlaze;

/// <summary>Marker: the job / listener / notification runs through the queue.</summary>
public interface IShouldQueue;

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

    protected static TService Service<TService>() where TService : notnull => ServiceScope.Current.GetRequiredService<TService>();

    public PendingDispatch Dispatch() => new(this);
}

public sealed class PendingDispatch(Job job)
{
    string? queue, connection;
    TimeSpan? delay;

    public PendingDispatch OnQueue(string name) { queue = name; return this; }
    public PendingDispatch OnConnection(string name) { connection = name; return this; }
    public PendingDispatch Delay(TimeSpan by) { delay = by; return this; }

    public TaskAwaiter GetAwaiter() => Send().GetAwaiter();

    // A job without IShouldQueue runs immediately, like Laravel's dispatch().
    Task Send() => job is IShouldQueue ? Queue.Push(job, queue, delay, connection) : job.Handle();
}

public interface IQueue
{
    Task Push(Job job, string? queue = null, TimeSpan? delay = null, string? connection = null);
}

public static class Queue
{
    public static Task Push(Job job, string? queue = null, TimeSpan? delay = null, string? connection = null) =>
        Facade.Resolve<IQueue>().Push(job, queue, delay, connection);

    public static Task Later(TimeSpan delay, Job job, string? queue = null) => Push(job, queue, delay);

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
public static class JobSerializer
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new ModelReferenceConverterFactory() },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver().WithAddedModifier(OnlyPayload),
    };

    internal sealed record Envelope(string Uuid, string DisplayName, string Job, int MaxTries, int[] Backoff, JsonElement Data);

    internal static string Serialize(Job job) => JsonSerializer.Serialize(new Envelope(
        Guid.NewGuid().ToString(), job.GetType().Name, job.GetType().AssemblyQualifiedName!,
        Math.Max(1, job.Tries), job.Backoff.Length > 0 ? job.Backoff : [0],
        JsonSerializer.SerializeToElement(job, job.GetType(), Options)), Options);

    internal static Envelope Read(string payload) => JsonSerializer.Deserialize<Envelope>(payload, Options)!;

    /// <summary>Needs an active scope: models in the payload are re-fetched from the database.</summary>
    internal static Job Restore(Envelope envelope, int attempts)
    {
        var type = Type.GetType(envelope.Job, throwOnError: true)!;
        var job = (Job)envelope.Data.Deserialize(type, Options)!;
        job.Attempts = attempts;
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
