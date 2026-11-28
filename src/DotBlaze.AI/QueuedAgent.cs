namespace DotBlaze.ArtificialIntelligence;

/// <summary>A serializable agent invocation; the agent and its dependencies are resolved again by the worker.</summary>
public class QueuedAgent : Job, IShouldQueue
{
    public string AgentType { get; init; } = typeof(Agent).AssemblyQualifiedName!;
    public string Prompt { get; init; } = "";
    public AiOptions? Options { get; init; }
    public string? Owner { get; init; }
    public string? ConversationId { get; init; }
    /// <summary>The channel's full name, including "private-" or "presence-" when applicable.</summary>
    public string? BroadcastChannel { get; init; }
    public string? Instructions { get; init; }
    public List<Microsoft.Extensions.AI.ChatMessage> Messages { get; init; } = [];
    public List<Microsoft.Extensions.AI.AIContent> Attachments { get; init; } = [];
    public int? ContextLimit { get; init; }
    public AgentContextBudget? ContextBudget { get; init; }
    public QueuedChatOptions? ChatOptions { get; init; }
    public string? StructuredType { get; init; }
    public List<string>? Labels { get; init; }
    public List<string> TypedThenHandlers { get; init; } = [];
    /// <summary>Assembly-qualified <see cref="IAgentResponseHandler"/> types run after completion.</summary>
    public List<string> ThenHandlers { get; init; } = [];
    /// <summary>Assembly-qualified <see cref="IAgentFailureHandler"/> types run after the final failure.</summary>
    public List<string> CatchHandlers { get; init; } = [];

    public override async Task Handle()
    {
        var agent = Ai.MakeAgent(Type.GetType(AgentType, throwOnError: true)!);
        if (Instructions is not null) agent.WithInstructions(Instructions);
        if (ContextLimit is { } limit) agent.WithContextLimit(limit);
        if (ContextBudget is { } budget) agent.WithContextTokenBudget(budget.MaxTokens, budget.Summarize, budget.MaxSummaryTokens);
        if (Messages.Count > 0) agent.WithMessages(Messages);
        if (ConversationId is not null)
            agent.Continue(ConversationId, Owner ?? throw new InvalidOperationException("Continuing a conversation requires its owner."));
        else if (Owner is not null) agent.ForUser(Owner);
        if (StructuredType is not null && Labels is not null)
            throw new InvalidOperationException("A queued invocation cannot be both structured and classification.");
        if ((StructuredType is not null || Labels is not null) && BroadcastChannel is not null)
            throw new NotSupportedException("Typed queued results do not broadcast unvalidated streaming output.");
        if (StructuredType is { } type)
        {
            var method = typeof(QueuedAgent).GetMethod(nameof(Structured), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            await (Task)method.MakeGenericMethod(Type.GetType(type, throwOnError: true)!).Invoke(this, [agent])!;
            return;
        }
        if (Labels is { } labels)
        {
            await Completed(await agent.ClassifyResponse(Prompt, labels, Options, ChatOptions?.Restore(), Cancellation, Attachments), agent);
            return;
        }
        if (BroadcastChannel is null)
        {
            var response = await agent.Prompt(Prompt, Options, ChatOptions?.Restore(), cancellationToken: Cancellation, attachments: Attachments);
            await Event.Dispatch(new AgentCompleted(agent.GetType().FullName!, response));
            await Completed(response);
            return;
        }
        AgentResponse? streamed = null;
        await foreach (var update in agent.Stream(Prompt, Options, ChatOptions?.Restore(), cancellationToken: Cancellation, attachments: Attachments).Then(r => streamed = r))
            await Broadcast.Send(new AgentStreamBroadcast(BroadcastChannel, "ai.update", update));
        await Broadcast.Send(new AgentStreamBroadcast(BroadcastChannel, "ai.completed", new { agent.ConversationId }));
        await Completed(streamed!);
    }

    async Task Structured<T>(Agent agent) =>
        await Completed(await agent.Structured<T>(Prompt, Options, ChatOptions?.Restore(), Cancellation, attachments: Attachments), agent);

    async Task Completed<T>(StructuredAgentResponse<T> result, Agent agent)
    {
        await Event.Dispatch(new AgentCompleted(agent.GetType().FullName!, result.Response));
        await Event.Dispatch(new AgentCompleted<T>(agent.GetType().FullName!, result));
        await Completed(result.Response);
        foreach (var handler in TypedThenHandlers)
            await QueuedAgentCallbacks.Create<IAgentResponseHandler<T>>(handler).Handle(result);
    }

    async Task Completed(AgentResponse response)
    {
        foreach (var handler in ThenHandlers)
            await QueuedAgentCallbacks.Create<IAgentResponseHandler>(handler).Handle(response);
    }

    public override async Task Failed(Exception exception)
    {
        if (BroadcastChannel is not null)
            await Broadcast.Send(new AgentStreamBroadcast(BroadcastChannel, "ai.failed", new { message = "AI generation failed." }));
        foreach (var handler in CatchHandlers)
            await QueuedAgentCallbacks.Create<IAgentFailureHandler>(handler).Handle(exception);
    }
}

public sealed class QueuedAgent<TAgent> : QueuedAgent where TAgent : Agent
{
    public QueuedAgent() => AgentType = typeof(TAgent).AssemblyQualifiedName!;
}

public sealed record AgentCompleted(string Agent, AgentResponse Response);

public sealed record AgentCompleted<T>(string Agent, StructuredAgentResponse<T> Response);

public sealed record AgentStreamBroadcast(string Channel, string Name, object Data) : IShouldBroadcastNow
{
    public IEnumerable<Channel> BroadcastOn() => [new Channel(Channel)];
    public string BroadcastAs() => Name;
    public object BroadcastWith() => Data;
}
