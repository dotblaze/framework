using System.Collections.Immutable;

namespace DotBlaze;

/// <summary>
/// Facade infrastructure: resolves services from the active scope, or from an installed fake.
/// Fakes are stored per async flow, so tests running in parallel do not overwrite each other.
/// </summary>
public static class Facade
{
    static readonly AsyncLocal<ImmutableDictionary<Type, object>?> fakes = new();

    public static T Resolve<T>() where T : notnull =>
        fakes.Value is { } swapped && swapped.TryGetValue(typeof(T), out var fake)
            ? (T)fake
            : ServiceScope.Current.GetRequiredService<T>();

    /// <summary>
    /// Replace the implementation of <typeparamref name="T"/> for the current async flow.
    /// Call it from the test method itself (not from an async helper), so the fake is visible to the code that follows.
    /// </summary>
    public static void Swap<T>(T instance) where T : notnull =>
        fakes.Value = (fakes.Value ?? ImmutableDictionary<Type, object>.Empty).SetItem(typeof(T), instance);
}
