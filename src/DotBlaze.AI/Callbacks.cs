using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.ArtificialIntelligence;

/// <summary>
/// A streamed agent response. Enumerate it (or call <see cref="Collect"/>); <see cref="Then(Func{AgentResponse, Task})"/>
/// callbacks run once the stream completes and the conversation is stored, <see cref="Catch(Func{Exception, Task})"/>
/// callbacks observe a failure before it propagates.
/// </summary>
public sealed class AgentStream : IAsyncEnumerable<ChatResponseUpdate>
{
    readonly Agent agent;
    readonly IAsyncEnumerable<ChatResponseUpdate> updates;
    readonly List<Func<AgentResponse, Task>> completed = [];
    readonly List<Func<Exception, Task>> failed = [];

    internal AgentStream(Agent agent, IAsyncEnumerable<ChatResponseUpdate> updates)
    {
        this.agent = agent;
        this.updates = updates;
    }

    public AgentStream Then(Func<AgentResponse, Task> callback) { completed.Add(callback); return this; }
    public AgentStream Then(Action<AgentResponse> callback) => Then(r => { callback(r); return Task.CompletedTask; });
    public AgentStream Catch(Func<Exception, Task> callback) { failed.Add(callback); return this; }
    public AgentStream Catch(Action<Exception> callback) => Catch(e => { callback(e); return Task.CompletedTask; });

    /// <summary>Consume the whole stream and return the aggregated response.</summary>
    public async Task<AgentResponse> Collect(CancellationToken cancellationToken = default)
    {
        List<ChatResponseUpdate> received = [];
        await foreach (var update in this.WithCancellation(cancellationToken)) received.Add(update);
        return new(received.ToChatResponse(), agent.ConversationId);
    }

    public async IAsyncEnumerator<ChatResponseUpdate> GetAsyncEnumerator(CancellationToken cancellationToken = default)
    {
        List<ChatResponseUpdate> received = [];
        await using var enumerator = updates.GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            bool next;
            try { next = await enumerator.MoveNextAsync(); }
            catch (Exception e) when (failed.Count > 0 && e is not OperationCanceledException)
            {
                foreach (var callback in failed) await callback(e);
                throw;
            }
            if (!next) break;
            received.Add(enumerator.Current);
            yield return enumerator.Current;
        }
        var response = new AgentResponse(received.ToChatResponse(), agent.ConversationId);
        foreach (var callback in completed) await callback(response);
    }
}

/// <summary>Runs on the queue worker after a queued agent completes. Resolved from the worker's container.</summary>
public interface IAgentResponseHandler
{
    Task Handle(AgentResponse response);
}

/// <summary>Receives a validated structured or classification result on the queue worker.</summary>
public interface IAgentResponseHandler<T>
{
    Task Handle(StructuredAgentResponse<T> response);
}

/// <summary>Runs on the queue worker when a queued agent fails for good. Resolved from the worker's container.</summary>
public interface IAgentFailureHandler
{
    Task Handle(Exception exception);
}

public static class QueuedAgentCallbacks
{
    /// <summary>Run <typeparamref name="THandler"/> on the worker with the response. Closures cannot be serialized, so handlers are classes.</summary>
    public static PendingDispatch Then<THandler>(this PendingDispatch dispatch) where THandler : IAgentResponseHandler
    {
        Job(dispatch).ThenHandlers.Add(typeof(THandler).AssemblyQualifiedName!);
        return dispatch;
    }

    /// <summary>Receive the validated result of QueueStructured or QueueClassify.</summary>
    public static PendingDispatch Then<T, THandler>(this PendingDispatch dispatch) where THandler : IAgentResponseHandler<T>
    {
        var job = Job(dispatch);
        var resultType = job.Labels is not null ? typeof(string) : job.StructuredType is { } name ? Type.GetType(name, throwOnError: true) : null;
        if (resultType != typeof(T)) throw new ArgumentException("Handler result type must match the queued result.");
        job.TypedThenHandlers.Add(typeof(THandler).AssemblyQualifiedName!);
        return dispatch;
    }

    /// <summary>Run <typeparamref name="THandler"/> on the worker when the job fails for good.</summary>
    public static PendingDispatch Catch<THandler>(this PendingDispatch dispatch) where THandler : IAgentFailureHandler
    {
        Job(dispatch).CatchHandlers.Add(typeof(THandler).AssemblyQualifiedName!);
        return dispatch;
    }

    static QueuedAgent Job(PendingDispatch dispatch) => dispatch.Job as QueuedAgent
        ?? throw new InvalidOperationException("Then/Catch handlers apply to queued agents.");

    internal static T Create<T>(string type) where T : class
    {
        var handler = Type.GetType(type, throwOnError: true)!;
        if (!typeof(T).IsAssignableFrom(handler)) throw new InvalidOperationException($"{handler} does not implement {typeof(T).Name}.");
        return (T)ActivatorUtilities.CreateInstance(ServiceScope.Current, handler);
    }
}
