using System.Collections;
using System.Text.Json;

namespace DotBlaze;

/// <summary>JSON-serializable metadata scoped to a request, command, or queued job.</summary>
public static class Context
{
    static readonly AsyncLocal<ContextRepository?> current = new();
    internal static ContextRepository? Bound => current.Value;
    static ContextRepository Repository => current.Value ?? Facade.Resolve<ContextRepository>();
    public static void Add(string key, object? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        Repository.Set(key, JsonSerializer.SerializeToElement(value, JsonSerializerOptions.Web));
    }
    public static T? Get<T>(string key, T? fallback = default) =>
        Repository.Snapshot().TryGetValue(key, out var value) ? value.Deserialize<T>(JsonSerializerOptions.Web) : fallback;
    public static bool Has(string key) => Repository.Snapshot().ContainsKey(key);
    public static void Forget(string key) => Repository.Remove(key);
    public static void Flush() => Repository.Replace([]);
    public static IReadOnlyDictionary<string, JsonElement> All() => Snapshot();

    internal static Dictionary<string, JsonElement> Snapshot() =>
        current.Value?.Snapshot() ?? [];

    internal static void Restore(Dictionary<string, JsonElement>? values) => Repository.Replace(values ?? []);

    internal static IDisposable Bind(IServiceProvider services)
    {
        var scope = new ContextScope(current.Value);
        current.Value = services.GetService<ContextRepository>();
        return scope;
    }

    /// <summary>Isolate context changes in the current async flow. Dispose to restore the previous snapshot.</summary>
    public static IDisposable Fork() => Scope(Repository.Snapshot());

    internal static IDisposable Scope(Dictionary<string, JsonElement>? values)
    {
        var previous = current.Value;
        var repository = new ContextRepository();
        repository.Replace(values ?? []);
        current.Value = repository;
        return new ContextScope(previous);
    }

    sealed class ContextScope(ContextRepository? previous) : IDisposable
    {
        public void Dispose() => current.Value = previous;
    }
}

internal sealed class ContextRepository
{
    readonly object gate = new();
    Dictionary<string, JsonElement> values = [];
    public Dictionary<string, JsonElement> Snapshot() { lock (gate) return new(values); }
    public void Set(string key, JsonElement value) { lock (gate) values[key] = value; }
    public void Remove(string key) { lock (gate) values.Remove(key); }
    public void Replace(Dictionary<string, JsonElement> data) { lock (gate) values = new(data); }
}

// Logging providers may enumerate structured scopes or render them with ToString().
internal sealed class ContextLogScope(ContextRepository? repository) : IEnumerable<KeyValuePair<string, object?>>
{
    Dictionary<string, JsonElement> Snapshot() => (Context.Bound ?? repository)?.Snapshot() ?? [];
    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() =>
        Snapshot().Select(p => new KeyValuePair<string, object?>(p.Key, p.Value)).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public override string ToString() => JsonSerializer.Serialize(Snapshot());
}
