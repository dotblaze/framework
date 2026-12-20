using DotBlaze.Settings;

namespace DotBlaze.Automation;

/// <summary>Resolve the catalog from trusted, authorized actions for the active tenant on every request.</summary>
public sealed class Builder<T>(string scope, string name, IReadOnlyDictionary<string, Step<T>> catalog, Func<Task<bool>> canPublish)
{
    Setting<string[]> Published => new("recipes." + name, [], scope: scope);
    Recipe<T> Compile(string[] names)
    {
        if (names.Length is 0 or > 32 || names.Distinct().Count() != names.Length ||
            names.Any(key => string.IsNullOrEmpty(key) || !catalog.TryGetValue(key, out var step) || step.Name != key))
            throw new ArgumentException("Unknown or repeated action.");
        var key = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(scope + "/" + name)));
        return new(key, names.Select(action => catalog[action]).ToArray());
    }

    public async Task<SettingValue<string[]>> Read()
    {
        var state = await Published.ReadFresh();
        if (state.Overridden) Compile(state.Value);
        return state;
    }
    public async Task Publish(string[] names, long revision)
    {
        if (!await canPublish()) throw new AuthorizationException();
        var steps = names.ToArray();
        Compile(steps);
        await Published.Set(steps, revision);
    }
    public Task<List<string>> Simulate(string[] names, T input) => Compile(names).Run("preview", input, true);
    public async Task<List<string>> Run(string eventId, T input) =>
        await Compile((await Read()).Value).Run(eventId, input);
}
