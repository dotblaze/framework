using System.Collections;

namespace DotBlaze.Support;

/// <summary>Laravel-style array helpers for nested dictionaries with dot notation.</summary>
public static class Arr
{
    public static T? Get<T>(IDictionary<string, object?> data, string key, T? fallback = default)
        => TryGet(data, key, out var current) && current is T value ? value : fallback;

    static bool TryGet(IDictionary<string, object?> data, string key, out object? current)
    {
        current = data;
        foreach (var segment in key.Split('.'))
        {
            if (current is not IDictionary<string, object?> dict || !dict.TryGetValue(segment, out current))
                return false;
        }
        return true;
    }

    public static bool Has(IDictionary<string, object?> data, params string[] keys) =>
        keys.Length > 0 && keys.All(key => TryGet(data, key, out _));

    public static bool HasAny(IDictionary<string, object?> data, params string[] keys) =>
        keys.Any(key => TryGet(data, key, out _));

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

    public static Dictionary<string, object?> Except(IDictionary<string, object?> data, params string[] keys) =>
        data.Where(pair => !keys.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value);

    public static void Forget(IDictionary<string, object?> data, params string[] keys)
    {
        foreach (var key in keys)
        {
            var last = key.LastIndexOf('.');
            if (last < 0) data.Remove(key);
            else if (TryGet(data, key[..last], out var parent) && parent is IDictionary<string, object?> dict)
                dict.Remove(key[(last + 1)..]);
        }
    }

    public static T? Pull<T>(IDictionary<string, object?> data, string key, T? fallback = default)
    {
        var value = Get(data, key, fallback);
        Forget(data, key);
        return value;
    }

    public static List<object?> Flatten(IEnumerable items, int depth = int.MaxValue)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(depth);
        var result = new List<object?>();
        foreach (var value in DataPath.Items(items) ?? [items])
        {
            if (depth > 0 && DataPath.Items(value) is { } nested) result.AddRange(Flatten(nested, depth - 1));
            else result.Add(value);
        }
        return result;
    }

    public static List<object?> Pluck(IEnumerable items, string key) =>
        (DataPath.Items(items) ?? [items]).Select(item => Functions.DataGet(item, key)).ToList();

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
