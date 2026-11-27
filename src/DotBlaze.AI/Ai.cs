using DotBlaze.ArtificialIntelligence;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze;

/// <summary>AI agents and generation. Inject <see cref="IAi"/> to use the same services without the facade.</summary>
public static class Ai
{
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

    public static Task<AiResult<T>> Generate<T>(AiRequest<T> request, AiOptions? options = null, CancellationToken cancellationToken = default) =>
        (AiFakes.Find(request.Operation) ?? Facade.Resolve<IAi>()).Generate(request, options, cancellationToken);

    public static AiFake Fake(params string[] responses)
    {
        var fake = new AiFake();
        foreach (var response in responses) fake.Respond(response);
        AiFakes.Reset(fake);
        Facade.Swap<IAi>(fake);
        return fake;
    }
}
