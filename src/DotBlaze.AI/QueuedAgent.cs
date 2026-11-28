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
    /// <summary>Assembly-qualified <see cref="IAgentResponseHandler"/> types run after completion.</summary>
    public List<string> ThenHandlers { get; init; } = [];
    /// <summary>Assembly-qualified <see cref="IAgentFailureHandler"/> types run after the final failure.</summary>
    public List<string> CatchHandlers { get; init; } = [];

    public override async Task Handle()
    {
        var agent = Ai.MakeAgent(Type.GetType(AgentType, throwOnError: true)!);
        if (Instructions is not null) agent.WithInstructions(Instructions);
        if (ContextLimit is { } limit) agent.WithContextLimit(limit);
        if (Messages.Count > 0) agent.WithMessages(Messages);
        if (ConversationId is not null)
            agent.Continue(ConversationId, Owner ?? throw new InvalidOperationException("Continuing a conversation requires its owner."));
        else if (Owner is not null) agent.ForUser(Owner);
        if (BroadcastChannel is null)
        {
            var response = await agent.Prompt(Prompt, Options, cancellationToken: Cancellation, attachments: Attachments);
            await Event.Dispatch(new AgentCompleted(agent.GetType().FullName!, response));
            await Completed(response);
            return;
        }
        AgentResponse? streamed = null;
        await foreach (var update in agent.Stream(Prompt, Options, cancellationToken: Cancellation, attachments: Attachments).Then(r => streamed = r))
            await Broadcast.Send(new AgentStreamBroadcast(BroadcastChannel, "ai.update", update));
        await Broadcast.Send(new AgentStreamBroadcast(BroadcastChannel, "ai.completed", new { agent.ConversationId }));
        await Completed(streamed!);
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

public sealed record AgentStreamBroadcast(string Channel, string Name, object Data) : IShouldBroadcastNow
{
    public IEnumerable<Channel> BroadcastOn() => [new Channel(Channel)];
    public string BroadcastAs() => Name;
    public object BroadcastWith() => Data;
}
