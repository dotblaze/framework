using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text.Json;

namespace DotBlaze;

/// <summary>Event marker (optional; any object can be dispatched).</summary>
public interface IEvent;

/// <summary>Dispatch this event only after the current database transaction commits (right away without one).</summary>
public interface IShouldDispatchAfterCommit;

/// <summary>
/// Several listeners in one class, like Laravel's event subscribers; discovered automatically from the application
/// assembly. One instance is created at startup (constructor services must be singletons; use facades in handlers).
/// <code>
/// public class UserEventSubscriber : IEventSubscriber
/// {
///     public void Subscribe(EventSubscriptions events)
///     {
///         events.Listen&lt;Registered&gt;(HandleRegistered);
///         events.Listen("eloquent.deleted: *", (name, e) => Log.Info(name));
///     }
/// }
/// </code>
/// </summary>
public interface IEventSubscriber
{
    void Subscribe(EventSubscriptions events);
}

public sealed class EventSubscriptions(IEventDispatcher dispatcher)
{
    public void Listen<TEvent>(Func<TEvent, Task> handler) => dispatcher.Listen(typeof(TEvent), e => handler((TEvent)e));
    public void Listen<TEvent>(Action<TEvent> handler) => Listen<TEvent>(e => { handler(e); return Task.CompletedTask; });
    public void Listen(string pattern, Func<string, object, Task> handler) => dispatcher.Listen(pattern, handler);
}

/// <summary>
/// Observe a model's events with a class whose methods are named after them (<c>Creating</c>, <c>Created</c>, <c>Updating</c>,
/// <c>Updated</c>, <c>Saving</c>, <c>Saved</c>, <c>Deleting</c>, <c>Deleted</c>, <c>Restoring</c>, <c>Restored</c>), each taking the model.
/// The observer is created per event with services from DI.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class ObservedByAttribute(params Type[] observers) : Attribute
{
    public Type[] Observers => observers;
}

/// <summary>
/// Event listener; discovered automatically from the application assembly.
/// Add <see cref="IShouldQueue"/> to run it through the queue.
/// The constructor may take services from DI.
/// </summary>
public abstract class Listener<TEvent>
{
    public abstract Task Handle(TEvent e);

    // Options for queued listeners (IShouldQueue), like the properties of Laravel's queued listeners.

    /// <summary>The queue to push to (default: the connection's default queue).</summary>
    public virtual string? Queue => null;
    public virtual string? Connection => null;
    public virtual TimeSpan? Delay => null;
    public virtual int Tries => 1;
    public virtual int[] Backoff => [0];
    /// <summary>Queue the listener only after the current database transaction commits.</summary>
    public virtual bool AfterCommit => false;

    /// <summary>Whether to queue the listener for this event at all (queued listeners only).</summary>
    public virtual bool ShouldQueue(TEvent e) => true;

    /// <summary>Called when the queued listener fails for good.</summary>
    public virtual Task Failed(TEvent e, Exception exception) => Task.CompletedTask;
}

public interface IEventDispatcher
{
    Task Dispatch(object e);
    void Listen(Type eventType, Func<object, Task> handler);

    /// <summary>A wildcard listener on event names (see <see cref="Event.NameOf"/>), e.g. "eloquent.created: *".</summary>
    void Listen(string pattern, Func<string, object, Task> handler) { }
}

public static class Event
{
    public static Task Dispatch(object e) => Facade.Resolve<IEventDispatcher>().Dispatch(e);

    public static void Listen<TEvent>(Func<TEvent, Task> handler) =>
        Facade.Resolve<IEventDispatcher>().Listen(typeof(TEvent), e => handler((TEvent)e));

    public static void Listen<TEvent>(Action<TEvent> handler) =>
        Listen<TEvent>(e => { handler(e); return Task.CompletedTask; });

    /// <summary>
    /// Listen to every event whose name matches a pattern with <c>*</c> wildcards. An event's name is its full type name
    /// (<c>SampleApp.Events.OrderShipped</c>); model events are named like Laravel's: <c>eloquent.created: SampleApp.Models.Post</c>.
    /// <code>Event.Listen("eloquent.*: SampleApp.Models.Post", (name, e) => ...)</code>
    /// </summary>
    public static void Listen(string pattern, Func<string, object, Task> handler) => Facade.Resolve<IEventDispatcher>().Listen(pattern, handler);

    public static void Listen(string pattern, Action<string, object> handler) =>
        Listen(pattern, (name, e) => { handler(name, e); return Task.CompletedTask; });

    /// <summary>The name wildcard listeners match against.</summary>
    public static string NameOf(object e)
    {
        var type = e.GetType();
        if (e is IModelEvent model) return $"eloquent.{model.Kind}: {model.ModelType.FullName}";
        return type.FullName ?? type.Name;
    }

    /// <summary>Register an observer for a model (also possible with <see cref="ObservedByAttribute"/>).</summary>
    public static void Observe<TModel, TObserver>() where TModel : Model<TModel>, new() =>
        ModelObservers.Register(Facade.Resolve<IEventDispatcher>(), typeof(TModel), typeof(TObserver));

    /// <summary>Record events without running listeners (including model events).</summary>
    public static EventFake Fake()
    {
        var fake = new EventFake();
        Facade.Swap<IEventDispatcher>(fake);
        return fake;
    }
}

internal sealed class EventDispatcher : IEventDispatcher
{
    readonly ILookup<Type, Type> listeners;
    readonly ConcurrentDictionary<Type, ImmutableList<Func<object, Task>>> closures = new();
    ImmutableList<(System.Text.RegularExpressions.Regex Pattern, Func<string, object, Task> Handler)> wildcards = [];

    public EventDispatcher(AppAssembly app, IServiceProvider services)
    {
        listeners = app.Types(typeof(Listener<>)).ToLookup(t => ListenerEventType(t)!);
        foreach (var model in app.Types(typeof(Model<>)))
            foreach (var observer in model.GetCustomAttributes<ObservedByAttribute>().SelectMany(a => a.Observers))
                ModelObservers.Register(this, model, observer);
        var subscriptions = new EventSubscriptions(this);
        foreach (var subscriber in app.Types(typeof(IEventSubscriber)))
            ((IEventSubscriber)ActivatorUtilities.CreateInstance(services, subscriber)).Subscribe(subscriptions);
    }

    public Task Dispatch(object e) =>
        e is IShouldDispatchAfterCommit ? DB.AfterCommit(() => DispatchNow(e)) : DispatchNow(e);

    async Task DispatchNow(object e)
    {
        if (e is not IModelEvent) Instrumentation.Emit(() => new EventDispatched(e));
        foreach (var type in TypesOf(e.GetType()))
        {
            foreach (var listener in listeners[type])
            {
                if (typeof(IShouldQueue).IsAssignableFrom(listener))
                    await QueueListener(listener, e);
                else
                    await Invoke(listener, e, ServiceScope.Current);
            }
            if (closures.TryGetValue(type, out var handlers))
                foreach (var handler in handlers) await handler(e);
        }

        if (e is IShouldBroadcast broadcast) await ServiceScope.Current.GetRequiredService<Broadcaster>().Dispatch(broadcast);

        var current = wildcards;
        if (current.Count == 0) return;
        var name = Event.NameOf(e);
        foreach (var (pattern, handler) in current)
            if (pattern.IsMatch(name)) await handler(name, e);
    }

    static async Task QueueListener(Type listener, object e)
    {
        // An instance only to read its options (it may take services in its constructor).
        dynamic options = ActivatorUtilities.CreateInstance(ServiceScope.Current, listener);
        if (!(bool)options.ShouldQueue((dynamic)e)) return;
        // Like jobs: a listener that sets no Tries/Backoff gets the worker's defaults.
        var job = CallQueuedListener.For(listener, e,
            Job.Declares(listener, nameof(Listener<object>.Tries), typeof(Listener<>)) ? (int)options.Tries : null,
            Job.Declares(listener, nameof(Listener<object>.Backoff), typeof(Listener<>)) ? (int[])options.Backoff : null);
        var pending = job.Dispatch();
        if ((string?)options.Queue is { } queue) _ = pending.OnQueue(queue);
        if ((string?)options.Connection is { } connection) _ = pending.OnConnection(connection);
        if ((TimeSpan?)options.Delay is { } delay) _ = pending.Delay(delay);
        if ((bool)options.AfterCommit) _ = pending.AfterCommit();
        await pending;
    }

    public void Listen(Type eventType, Func<object, Task> handler) =>
        closures.AddOrUpdate(eventType, _ => [handler], (_, list) => list.Add(handler));

    public void Listen(string pattern, Func<string, object, Task> handler)
    {
        var regex = new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", ".*") + "$");
        ImmutableInterlocked.Update(ref wildcards, list => list.Add((regex, handler)));
    }

    internal static Task Invoke(Type listener, object e, IServiceProvider services)
    {
        var instance = ActivatorUtilities.CreateInstance(services, listener);
        try { return (Task)listener.GetMethod(nameof(Listener<object>.Handle), [ListenerEventType(listener)!])!.Invoke(instance, [e])!; }
        catch (TargetInvocationException wrapped) when (wrapped.InnerException is { } inner)
        {
            // A Handle that throws before its first await: rethrow the listener's own exception, not the reflection wrapper.
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inner).Throw();
            throw;
        }
    }

    static Type? ListenerEventType(Type listener)
    {
        for (var b = listener.BaseType; b is not null; b = b.BaseType)
            if (b.IsGenericType && b.GetGenericTypeDefinition() == typeof(Listener<>)) return b.GetGenericArguments()[0];
        return null;
    }

    // Listeners for the event's base classes / interfaces are also called.
    static IEnumerable<Type> TypesOf(Type type)
    {
        for (var t = type; t is not null && t != typeof(object); t = t.BaseType) yield return t;
        foreach (var i in type.GetInterfaces()) yield return i;
    }
}

/// <summary>Internal job for queued listeners.</summary>
public sealed class CallQueuedListener : Job, IShouldQueue
{
    public required string Listener { get; init; }
    public required string EventType { get; init; }
    public required JsonElement Payload { get; init; }
    /// <summary>The listener's Tries; null when it sets none (the worker's default applies).</summary>
    public int? MaxTries { get; init; }
    public int[]? BackoffSeconds { get; init; }

    public override int Tries => MaxTries ?? 1;
    public override int[] Backoff => BackoffSeconds ?? [0];
    internal override bool Encrypted => IsEncrypted(Listener);
    internal override Type RoutedType => Type.GetType(Listener) ?? GetType();
    internal override bool DeclaresTries => MaxTries is not null;
    internal override bool DeclaresBackoff => BackoffSeconds is not null;

    internal static CallQueuedListener For(Type listener, object e, int? tries = null, int[]? backoff = null) => new()
    {
        Listener = listener.AssemblyQualifiedName!,
        EventType = e.GetType().AssemblyQualifiedName!,
        Payload = JsonSerializer.SerializeToElement(e, e.GetType(), JobSerializer.Options),
        MaxTries = tries,
        BackoffSeconds = backoff,
    };

    object Event() => Payload.Deserialize(Type.GetType(EventType, throwOnError: true)!, JobSerializer.Options)!;

    public override Task Handle() => EventDispatcher.Invoke(Type.GetType(Listener, throwOnError: true)!, Event(), ServiceScope.Current);

    public override Task Failed(Exception exception)
    {
        var type = Type.GetType(Listener, throwOnError: true)!;
        var e = Event();
        var instance = ActivatorUtilities.CreateInstance(ServiceScope.Current, type);
        try { return (Task)type.GetMethod(nameof(Listener<object>.Failed), [e.GetType(), typeof(Exception)])!.Invoke(instance, [e, exception])!; }
        catch (TargetInvocationException wrapped) when (wrapped.InnerException is { } inner)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inner).Throw();
            throw;
        }
    }
}

public sealed class EventFake : IEventDispatcher
{
    readonly List<object> dispatched = [];

    public IReadOnlyList<object> All { get { lock (dispatched) return [.. dispatched]; } }
    public IEnumerable<TEvent> Dispatched<TEvent>() => All.OfType<TEvent>();

    public Task Dispatch(object e)
    {
        lock (dispatched) dispatched.Add(e);
        return Task.CompletedTask;
    }

    public void Listen(Type eventType, Func<object, Task> handler) { }

    public void AssertDispatched<TEvent>(Func<TEvent, bool>? predicate = null)
    {
        if (!Dispatched<TEvent>().Any(e => predicate?.Invoke(e) ?? true))
            throw new InvalidOperationException($"Event {typeof(TEvent).Name} was not dispatched.");
    }

    public void AssertNotDispatched<TEvent>(Func<TEvent, bool>? predicate = null)
    {
        if (Dispatched<TEvent>().Any(e => predicate?.Invoke(e) ?? true))
            throw new InvalidOperationException($"Event {typeof(TEvent).Name} was not expected, but was dispatched.");
    }

    public void AssertNothingDispatched()
    {
        if (All.Count > 0) throw new InvalidOperationException($"Expected no events, but {All.Count} were dispatched.");
    }
}

// ---- model events ----

/// <summary>A model event (Creating, Created, ...), whatever the model type.</summary>
public interface IModelEvent : IEvent
{
    /// <summary>"creating", "created", "forceDeleting", ...</summary>
    string Kind { get; }
    Type ModelType { get; }
    object Model { get; }
}

public abstract record ModelEvent<T>(T Model) : IModelEvent
{
    public string Kind => System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(GetType().Name.Split('`')[0]);
    public Type ModelType => typeof(T);
    object IModelEvent.Model => Model!;
}

public sealed record Saving<T>(T Model) : ModelEvent<T>(Model);
public sealed record Saved<T>(T Model) : ModelEvent<T>(Model);
public sealed record Creating<T>(T Model) : ModelEvent<T>(Model);
public sealed record Created<T>(T Model) : ModelEvent<T>(Model);
public sealed record Updating<T>(T Model) : ModelEvent<T>(Model);
public sealed record Updated<T>(T Model) : ModelEvent<T>(Model);
public sealed record Deleting<T>(T Model) : ModelEvent<T>(Model);
public sealed record Deleted<T>(T Model) : ModelEvent<T>(Model);
public sealed record Restoring<T>(T Model) : ModelEvent<T>(Model);
public sealed record Restored<T>(T Model) : ModelEvent<T>(Model);
public sealed record Trashed<T>(T Model) : ModelEvent<T>(Model);
public sealed record ForceDeleting<T>(T Model) : ModelEvent<T>(Model);
public sealed record ForceDeleted<T>(T Model) : ModelEvent<T>(Model);

internal static class ModelObservers
{
    static readonly string[] Kinds = ["Saving", "Saved", "Creating", "Created", "Updating", "Updated", "Deleting", "Deleted", "Restoring", "Restored", "Trashed", "ForceDeleting", "ForceDeleted"];

    public static void Register(IEventDispatcher dispatcher, Type model, Type observer)
    {
        foreach (var kind in Kinds)
        {
            var method = observer.GetMethod(kind, BindingFlags.Public | BindingFlags.Instance, [model]);
            if (method is null) continue;
            var eventType = typeof(Event).Assembly.GetType($"DotBlaze.{kind}`1")!.MakeGenericType(model);
            dispatcher.Listen(eventType, async e =>
            {
                var instance = ActivatorUtilities.CreateInstance(ServiceScope.Current, observer);
                if (method.Invoke(instance, [((IModelEvent)e).Model]) is Task task) await task;
            });
        }
    }
}
