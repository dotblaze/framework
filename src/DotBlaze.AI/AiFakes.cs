using System.Collections.Immutable;

namespace DotBlaze.ArtificialIntelligence;

internal static class AiFakes
{
    static readonly AsyncLocal<ImmutableDictionary<string, AiFake>?> current = new();

    internal static AiFake? Find(string operation) =>
        current.Value?.GetValueOrDefault(operation) ?? current.Value?.GetValueOrDefault("*");

    internal static AiFake Install(string operation)
    {
        var fake = new AiFake();
        current.Value = (current.Value ?? ImmutableDictionary<string, AiFake>.Empty).SetItem(operation, fake);
        return fake;
    }

    internal static void Reset(AiFake fake) =>
        current.Value = ImmutableDictionary<string, AiFake>.Empty.Add("*", fake);

    internal static AiFake Required(string operation) =>
        Find(operation) ?? throw new InvalidOperationException($"Call Fake() for '{operation}' before making assertions.");

    internal static string AgentKey(Type type) => "agent:" + type.AssemblyQualifiedName;

    internal static void AssertGenerated<TRequest>(string operation, Func<TRequest, bool>? predicate) where TRequest : AiRequest =>
        Required(operation).AssertCalled(operation, call => call.Input is TRequest request && (predicate?.Invoke(request) ?? true));

    internal static void AssertNotGenerated<TRequest>(string operation, Func<TRequest, bool>? predicate) where TRequest : AiRequest =>
        Required(operation).AssertNotCalled(operation, call => call.Input is TRequest request && (predicate?.Invoke(request) ?? true));
}
