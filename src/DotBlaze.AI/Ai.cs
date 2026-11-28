using DotBlaze.ArtificialIntelligence;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze;

/// <summary>AI agents and generation. Inject <see cref="IAi"/> to use the same services without the facade.</summary>
public static class Ai
{
    /// <summary>Access the low-level chat client without agent tool execution or local conversation persistence.</summary>
    public static Microsoft.Extensions.AI.IChatClient Chat(AiOptions? options = null) => Facade.Resolve<IAi>().Chat(options);

    public static Agent Agent(string instructions = "") =>
        new(Facade.Resolve<IAi>(), Facade.Resolve<IConversationStore>()) { Instructions = instructions };

    public static TAgent Agent<TAgent>(params object[] arguments) where TAgent : Agent =>
        (TAgent)MakeAgent(typeof(TAgent), arguments);

    internal static Agent MakeAgent(Type type, params object[] arguments)
    {
        if (!typeof(Agent).IsAssignableFrom(type) || type.IsAbstract || type.ContainsGenericParameters)
            throw new ArgumentException("An agent must be a concrete Agent class.", nameof(type));
        return (Agent)ActivatorUtilities.CreateInstance(ServiceScope.Current, type, arguments);
    }

    /// <summary>Generate through the configured provider (or an installed fake), dispatching generation events.</summary>
    public static async Task<AiResult<T>> Generate<T>(AiRequest<T> request, AiOptions? options = null, CancellationToken cancellationToken = default)
    {
        var invocation = Guid.NewGuid();
        if (AiEvents.Before(invocation, request) is { } before) await AiEvents.Dispatch(before);
        var result = await (AiFakes.Find(request.Operation) ?? Facade.Resolve<IAi>()).Generate(request, options, cancellationToken);
        if (AiEvents.After(invocation, request, result) is { } after) await AiEvents.Dispatch(after);
        return result;
    }

    /// <summary>Estimate cost from <c>ai:providers:{provider}:pricing:{model}</c> (prices per million tokens).</summary>
    public static decimal? EstimateCost(string provider, string? model, Microsoft.Extensions.AI.UsageDetails? usage) =>
        usage is null ? null : AiPrice.From(ServiceScope.Current.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()
            .GetSection($"ai:providers:{provider}"), model)?.Estimate(usage);

    public static AiFake Fake(params string[] responses)
    {
        var fake = new AiFake();
        foreach (var response in responses) fake.Respond(response);
        AiFakes.Reset(fake);
        Facade.Swap<IAi>(fake);
        return fake;
    }
}
