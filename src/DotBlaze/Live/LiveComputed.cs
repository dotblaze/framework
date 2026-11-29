namespace DotBlaze;

/// <summary>Memoized values belonging to one component instance, which is recreated on each request.</summary>
internal sealed class LiveComputed
{
    readonly Dictionary<string, object?> values = new(StringComparer.Ordinal);

    public T Get<T>(Func<T> factory, string key)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (values.TryGetValue(key, out var value))
        {
            if (value is not Task { IsFaulted: true } and not Task { IsCanceled: true }) return (T)value!;
            values.Remove(key);
        }
        var result = factory();
        values[key] = result;
        return result;
    }

    public void Forget(params string[] names)
    {
        if (names.Length == 0) values.Clear();
        else foreach (var name in names) values.Remove(name);
    }
}
