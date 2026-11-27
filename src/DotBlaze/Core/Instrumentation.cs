using System.Collections.Immutable;
using System.Diagnostics;

namespace DotBlaze;

/// <summary>
/// Framework events for monitoring tools (Telescope, Pulse, Horizon) and your own code, like Laravel's
/// <c>DB::listen</c> or <c>Queue::after</c>. Listeners run synchronously where the event happens, so keep them cheap:
/// buffer what you need and write it later. An exception thrown by a listener is swallowed, so monitoring never breaks the app.
/// <code>
/// Instrumentation.Listen&lt;QueryExecuted&gt;(q =&gt; { if (q.Duration &gt; TimeSpan.FromSeconds(1)) Log.Warning(q.Sql); });
/// </code>
/// </summary>
public static class Instrumentation
{
    static int listeners;
    static readonly AsyncLocal<bool> paused = new();

    /// <summary>Listen to a framework event of this app (call it in a provider's <c>Boot</c>). Dispose the result to stop.</summary>
    public static IDisposable Listen<TEvent>(Action<TEvent> listener) where TEvent : class =>
        Facade.Resolve<InstrumentationHub>().Listen(listener);

    /// <summary>
    /// Emit no events in the current async flow until the result is disposed, e.g. while a monitoring tool writes its own
    /// records (its queries would be recorded again otherwise).
    /// </summary>
    public static IDisposable Pause()
    {
        var previous = paused.Value;
        paused.Value = true;
        return new Restore(() => paused.Value = previous);
    }

    /// <summary>True while <see cref="Pause"/> is in effect.</summary>
    public static bool IsPaused => paused.Value;

    internal static void Added() => Interlocked.Increment(ref listeners);
    internal static void Removed() => Interlocked.Decrement(ref listeners);

    /// <summary>The hub of the current scope when someone listens to <typeparamref name="TEvent"/>; check before building an expensive event.</summary>
    internal static InstrumentationHub? For<TEvent>()
    {
        if (Volatile.Read(ref listeners) == 0 || paused.Value) return null;
        var hub = ServiceScope.TryCurrent?.GetService<InstrumentationHub>();
        return hub is not null && hub.Has<TEvent>() ? hub : null;
    }

    internal static void Emit<TEvent>(TEvent e) where TEvent : class => For<TEvent>()?.Dispatch(e);

    internal static void Emit<TEvent>(Func<TEvent> build) where TEvent : class
    {
        if (For<TEvent>() is { } hub) hub.Dispatch(build());
    }

    sealed class Restore(Action action) : IDisposable
    {
        int done;
        public void Dispose() { if (Interlocked.Exchange(ref done, 1) == 0) action(); }
    }
}

/// <summary>The listeners of one application (singleton); see <see cref="Instrumentation"/>.</summary>
public sealed class InstrumentationHub
{
    ImmutableDictionary<Type, ImmutableList<Action<object>>> listeners = ImmutableDictionary<Type, ImmutableList<Action<object>>>.Empty;

    public IDisposable Listen<TEvent>(Action<TEvent> listener) where TEvent : class
    {
        Action<object> handler = e => listener((TEvent)e);
        ImmutableInterlocked.Update(ref listeners, map => map.SetItem(typeof(TEvent), (map.GetValueOrDefault(typeof(TEvent)) ?? []).Add(handler)));
        Instrumentation.Added();
        return new Subscription(() =>
        {
            ImmutableInterlocked.Update(ref listeners, map => map.SetItem(typeof(TEvent), (map.GetValueOrDefault(typeof(TEvent)) ?? []).Remove(handler)));
            Instrumentation.Removed();
        });
    }

    public bool Has<TEvent>() => listeners.TryGetValue(typeof(TEvent), out var list) && list.Count > 0;

    /// <summary>Run the listeners of this event's type. Listener exceptions are swallowed.</summary>
    public void Dispatch<TEvent>(TEvent e) where TEvent : class
    {
        if (!listeners.TryGetValue(typeof(TEvent), out var list)) return;
        foreach (var listener in list)
        {
            try { listener(e); }
            catch (Exception ex) { Debug.WriteLine($"Instrumentation listener for {typeof(TEvent).Name} failed: {ex}"); }
        }
    }

    sealed class Subscription(Action action) : IDisposable
    {
        int done;
        public void Dispose() { if (Interlocked.Exchange(ref done, 1) == 0) action(); }
    }
}

/// <summary>Where the exception handler leaves the exception it rendered, for <see cref="RequestHandled"/>.</summary>
internal sealed class RequestExceptionFeature
{
    public Exception? Exception { get; set; }
}

/// <summary>A request is about to run through the pipeline (after static files).</summary>
public sealed record RequestStarting(HttpContext Context);

/// <summary>
/// A request finished. <paramref name="Exception"/> is the exception that ended it, also when the exception handler rendered
/// an error page for it (the status is then the error page's). The user, route, and session are still available.
/// </summary>
public sealed record RequestHandled(HttpContext Context, TimeSpan Duration, Exception? Exception);

/// <summary>A SQL command ran. <paramref name="Bindings"/> are the parameter names and values.</summary>
public sealed record QueryExecuted(string Sql, IReadOnlyList<KeyValuePair<string, object?>> Bindings, TimeSpan Duration, string Connection);

/// <summary>What every job event carries. <paramref name="Name"/> is the job's class name; <paramref name="Payload"/> its JSON.</summary>
public abstract record JobEvent(string Uuid, string Name, string Connection, string Queue, string Payload);

/// <summary>A job was pushed onto a queue (not for the sync connection, whose jobs run right away).</summary>
public sealed record JobQueued(string Uuid, string Name, string Connection, string Queue, string Payload, TimeSpan? Delay)
    : JobEvent(Uuid, Name, Connection, Queue, Payload);

/// <summary>A worker is about to run a job (attempt 1, 2, ...).</summary>
public sealed record JobProcessing(string Uuid, string Name, string Connection, string Queue, string Payload, int Attempt)
    : JobEvent(Uuid, Name, Connection, Queue, Payload);

/// <summary>A job ran successfully.</summary>
public sealed record JobProcessed(string Uuid, string Name, string Connection, string Queue, string Payload, int Attempt, TimeSpan Duration)
    : JobEvent(Uuid, Name, Connection, Queue, Payload);

/// <summary>A job went back onto the queue: released by the job, or failed with retries left (<paramref name="Exception"/> set).</summary>
public sealed record JobReleased(string Uuid, string Name, string Connection, string Queue, string Payload, int Attempt, int Delay, TimeSpan Duration, Exception? Exception)
    : JobEvent(Uuid, Name, Connection, Queue, Payload);

/// <summary>A job failed for good and was stored in failed_jobs.</summary>
public sealed record JobFailed(string Uuid, string Name, string Connection, string Queue, string Payload, int Attempt, TimeSpan Duration, Exception Exception)
    : JobEvent(Uuid, Name, Connection, Queue, Payload);

/// <summary>A console command is starting (also commands run by the scheduler or <c>Artisan.Call</c>).</summary>
public sealed record CommandStarting(string Name, IReadOnlyList<string> Arguments);

/// <summary>A console command finished.</summary>
public sealed record CommandFinished(string Name, IReadOnlyList<string> Arguments, int ExitCode, TimeSpan Duration);

/// <summary>A scheduled task ran (<paramref name="Exception"/> set when it failed).</summary>
public sealed record ScheduledTaskFinished(string Task, string Expression, TimeSpan Duration, Exception? Exception);

/// <summary>An exception was reported through <see cref="Exceptions"/> (not for ignored ones).</summary>
public sealed record ExceptionReported(Exception Exception, LogLevel Level);

/// <summary>A cache read found the key.</summary>
public sealed record CacheHit(string Key, string Store);

/// <summary>A cache read did not find the key.</summary>
public sealed record CacheMissed(string Key, string Store);

/// <summary>A value was written to the cache (<paramref name="Ttl"/> null = forever).</summary>
public sealed record CacheKeyWritten(string Key, string Store, TimeSpan? Ttl);

/// <summary>A key was removed from the cache.</summary>
public sealed record CacheKeyForgotten(string Key, string Store);

/// <summary>
/// The <see cref="Http"/> client got a response, or failed to (<paramref name="Exception"/> set, <paramref name="Response"/> null).
/// The bodies are already read: use <paramref name="RequestBody"/> and <paramref name="ResponseBody"/>, not the messages' content.
/// </summary>
public sealed record HttpClientRequestSent(HttpRequestMessage Request, string? RequestBody, HttpResponseMessage? Response, string? ResponseBody,
    TimeSpan Duration, Exception? Exception);

/// <summary>A mail was sent (or written to the log/array mailer). <paramref name="Mailable"/> is its class (null for notifications).</summary>
public sealed record MailSent(MimeKit.MimeMessage Message, string Mailer, Type? Mailable);

/// <summary>A notification was delivered through one channel.</summary>
public sealed record NotificationSent(object Notifiable, Notification Notification, string Channel);

/// <summary>An application event was dispatched through <see cref="Event.Dispatch"/> (not framework model events).</summary>
public sealed record EventDispatched(object Event);

/// <summary>A gate ability or policy was checked.</summary>
public sealed record GateEvaluated(string Ability, bool Allowed, object? User, IReadOnlyList<object?> Arguments);
