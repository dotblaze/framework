using System.Collections;

namespace DotBlaze.Support;

/// <summary>Laravel-style array helpers for nested dictionaries with dot notation.</summary>
public static class Arr
{
    public static T? Get<T>(IDictionary<string, object?> data, string key, T? fallback = default)
    {
        object? current = data;
        foreach (var segment in key.Split('.'))
        {
            if (current is not IDictionary<string, object?> dict || !dict.TryGetValue(segment, out current))
                return fallback;
        }
        return current is T value ? value : fallback;
    }

    public static void Set(IDictionary<string, object?> data, string key, object? value)
    {
        var segments = key.Split('.');
        var current = data;
        foreach (var segment in segments[..^1])
        {
            if (!current.TryGetValue(segment, out var next) || next is not IDictionary<string, object?> child)
                current[segment] = child = new Dictionary<string, object?>();
            current = child;
        }
        current[segments[^1]] = value;
    }

    public static Dictionary<string, object?> Only(IDictionary<string, object?> data, params string[] keys) =>
        keys.Where(data.ContainsKey).ToDictionary(k => k, k => data[k]);

    public static Dictionary<string, object?> Dot(IDictionary<string, object?> data, string prefix = "")
    {
        var result = new Dictionary<string, object?>();
        foreach (var (key, value) in data)
        {
            if (value is IDictionary<string, object?> { Count: > 0 } nested)
                foreach (var (k, v) in Dot(nested, $"{prefix}{key}.")) result[k] = v;
            else
                result[prefix + key] = value;
        }
        return result;
    }

    public static Dictionary<string, object?> Undot(IDictionary<string, object?> flat)
    {
        var result = new Dictionary<string, object?>();
        foreach (var (key, value) in flat) Set(result, key, value);
        return result;
    }

    public static List<object?> Wrap(object? value) => value switch
    {
        null => [],
        string s => [s],
        IEnumerable items => items.Cast<object?>().ToList(),
        _ => [value],
    };
}
