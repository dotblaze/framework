using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text.Json;

namespace DotBlaze;

/// <summary>Event marker (optional; any object can be dispatched).</summary>
public interface IEvent;

/// <summary>
/// Event listener; discovered automatically from the application assembly.
/// Add <see cref="IShouldQueue"/> to run it through the queue.
/// The constructor may take services from DI.
/// </summary>
public abstract class Listener<TEvent>
{
    public abstract Task Handle(TEvent e);
}

public interface IEventDispatcher
{
    Task Dispatch(object e);
    void Listen(Type eventType, Func<object, Task> handler);
}

public static class Event
{
    public static Task Dispatch(object e) => Facade.Resolve<IEventDispatcher>().Dispatch(e);

    public static void Listen<TEvent>(Func<TEvent, Task> handler) =>
        Facade.Resolve<IEventDispatcher>().Listen(typeof(TEvent), e => handler((TEvent)e));

    public static void Listen<TEvent>(Action<TEvent> handler) =>
        Listen<TEvent>(e => { handler(e); return Task.CompletedTask; });

    /// <summary>Record events without running listeners (including model events).</summary>
    public static EventFake Fake()
    {
        var fake = new EventFake();
        Facade.Swap<IEventDispatcher>(fake);
        return fake;
    }
}

internal sealed class EventDispatcher(AppAssembly app) : IEventDispatcher
{
    readonly ILookup<Type, Type> listeners = app.Types(typeof(Listener<>))
        .ToLookup(t => ListenerEventType(t)!);

    readonly ConcurrentDictionary<Type, ImmutableList<Func<object, Task>>> closures = new();

    public async Task Dispatch(object e)
    {
        foreach (var type in TypesOf(e.GetType()))
        {
            foreach (var listener in listeners[type])
            {
                if (typeof(IShouldQueue).IsAssignableFrom(listener))
                    await Queue.Push(CallQueuedListener.For(listener, e));
                else
                    await Invoke(listener, e, ServiceScope.Current);
            }
            if (closures.TryGetValue(type, out var handlers))
                foreach (var handler in handlers) await handler(e);
        }
    }

    public void Listen(Type eventType, Func<object, Task> handler) =>
        closures.AddOrUpdate(eventType, _ => [handler], (_, list) => list.Add(handler));

    internal static Task Invoke(Type listener, object e, IServiceProvider services)
    {
        var instance = ActivatorUtilities.CreateInstance(services, listener);
        return (Task)listener.GetMethod(nameof(Listener<object>.Handle), [ListenerEventType(listener)!])!.Invoke(instance, [e])!;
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

    internal static CallQueuedListener For(Type listener, object e) => new()
    {
        Listener = listener.AssemblyQualifiedName!,
        EventType = e.GetType().AssemblyQualifiedName!,
        Payload = JsonSerializer.SerializeToElement(e, e.GetType(), JobSerializer.Options),
    };

    public override Task Handle()
    {
        var eventType = Type.GetType(EventType, throwOnError: true)!;
        var e = Payload.Deserialize(eventType, JobSerializer.Options)!;
        return EventDispatcher.Invoke(Type.GetType(Listener, throwOnError: true)!, e, ServiceScope.Current);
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
public sealed record Saving<T>(T Model) : IEvent;
public sealed record Saved<T>(T Model) : IEvent;
public sealed record Creating<T>(T Model) : IEvent;
public sealed record Created<T>(T Model) : IEvent;
public sealed record Updating<T>(T Model) : IEvent;
public sealed record Updated<T>(T Model) : IEvent;
public sealed record Deleting<T>(T Model) : IEvent;
public sealed record Deleted<T>(T Model) : IEvent;
