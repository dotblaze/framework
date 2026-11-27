using System.Collections;
using System.Globalization;

namespace DotBlaze.Support;

public static partial class Functions
{
    public static object? DataGet(object? target, string? key, object? fallback = null) =>
        key is null ? target : DataPath.Get(target, key.Split('.'), 0, fallback);

    public static T? DataGet<T>(object? target, string? key, T? fallback = default) =>
        DataGet(target, key, (object?)fallback) is T value ? value : fallback;

    public static void DataSet(object target, string key, object? value, bool overwrite = true)
    {
        DataPath.ValidateTarget(target);
        ArgumentNullException.ThrowIfNull(key);
        DataPath.Edit(target, key.Split('.'), 0, value, overwrite, forget: false);
    }

    public static void DataForget(object target, params string[] keys)
    {
        DataPath.ValidateTarget(target);
        foreach (var key in keys) DataPath.Edit(target, key.Split('.'), 0, null, overwrite: true, forget: true);
    }
}

internal static class DataPath
{
    internal static IEnumerable<object?>? Items(object? target) => target switch
    {
        IDictionary<string, object?> dictionary => dictionary.Values,
        IReadOnlyDictionary<string, object?> dictionary => dictionary.Values,
        IDictionary dictionary => dictionary.Values.Cast<object?>(),
        string => null,
        IEnumerable items => items.Cast<object?>(),
        _ => null,
    };

    internal static object? Get(object? target, string[] segments, int offset, object? fallback)
    {
        if (offset == segments.Length) return target;
        if (segments[offset] != "*")
            return TryRead(target, segments[offset], out var value) ? Get(value, segments, offset + 1, fallback) : fallback;
        if (Items(target) is not { } items) return fallback;
        var results = items.Select(item => Get(item, segments, offset + 1, fallback)).ToList();
        return segments.Skip(offset + 1).Contains("*")
            ? results.SelectMany(item => Items(item) ?? [item]).ToList()
            : results;
    }

    internal static void ValidateTarget(object target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.GetType().IsValueType || target is string)
            throw new ArgumentException("The root must be a dictionary, collection, or reference object.", nameof(target));
    }

    internal static void Edit(object target, string[] segments, int offset, object? value, bool overwrite, bool forget)
    {
        var key = segments[offset];
        if (key == "*")
        {
            var keys = target switch
            {
                IKeyedCollection collection => collection.UntypedPairs().Select(p => CollectionValues.Text(p.Key)).ToArray(),
                IDictionary<string, object?> dictionary => dictionary.Keys.ToArray(),
                IReadOnlyDictionary<string, object?> dictionary => dictionary.Keys.ToArray(),
                IDictionary dictionary => dictionary.Keys.Cast<string>().ToArray(),
                IList list => Enumerable.Range(0, list.Count)
                    .Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray(),
                _ => throw new ArgumentException("A mutation wildcard requires a dictionary, list, or array."),
            };
            // Remove list indices backwards so later indices remain valid.
            if (forget && offset == segments.Length - 1 && target is IList) Array.Reverse(keys);
            foreach (var member in keys) EditMember(target, member, segments, offset, value, overwrite, forget);
        }
        else EditMember(target, key, segments, offset, value, overwrite, forget);
    }

    static void EditMember(object target, string key, string[] segments, int offset, object? value, bool overwrite, bool forget)
    {
        var exists = TryRead(target, key, out var child);
        if (offset == segments.Length - 1)
        {
            if (forget) { if (exists) Remove(target, key); }
            else if (overwrite || !exists) Write(target, key, value);
            return;
        }
        if (forget && child is null) return;
        if (child is null && segments[offset + 1] == "*") return;
        var next = child ?? new Dictionary<string, object?>();
        Edit(next, segments, offset + 1, value, overwrite, forget);
        if (child is null || next.GetType().IsValueType) Write(target, key, next);
    }

    static bool TryRead(object? target, string key, out object? value)
    {
        value = null;
        switch (target)
        {
            case null: return false;
            case IKeyedCollection collection:
                var normalized = CollectionValues.Key(key);
                foreach (var pair in collection.UntypedPairs())
                    if (Equals(pair.Key, normalized)) { value = pair.Value; return true; }
                return false;
            case IDictionary<string, object?> dictionary: return dictionary.TryGetValue(key, out value);
            case IReadOnlyDictionary<string, object?> dictionary: return dictionary.TryGetValue(key, out value);
            case IDictionary dictionary:
                if (!dictionary.Contains(key)) return false;
                value = dictionary[key];
                return true;
            case string: return false;
            case IEnumerable items:
                if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var index)) return false;
                if (items is IList list)
                {
                    if (index >= list.Count) return false;
                    value = list[index];
                    return true;
                }
                var iterator = items.GetEnumerator();
                try
                {
                    for (var i = 0; i <= index; i++) if (!iterator.MoveNext()) return false;
                    value = iterator.Current;
                    return true;
                }
                finally { (iterator as IDisposable)?.Dispose(); }
            default:
                if (Property(target, key) is { GetMethod.IsPublic: true } property)
                {
                    value = property.GetValue(target);
                    return true;
                }
                if (Field(target, key) is not { } field) return false;
                value = field.GetValue(target);
                return true;
        }
    }

    static void Write(object target, string key, object? value)
    {
        switch (target)
        {
            case IKeyedCollection collection: collection.PutValue(CollectionValues.Key(key), value); return;
            case IDictionary<string, object?> dictionary: dictionary[key] = value; return;
            case IDictionary dictionary: dictionary[key] = value; return;
            case IList list: list[Index(key, list.Count)] = value; return;
        }
        if (Property(target, key) is { SetMethod.IsPublic: true } property) { property.SetValue(target, value); return; }
        if (Field(target, key) is { IsInitOnly: false } field) { field.SetValue(target, value); return; }
        throw new InvalidOperationException($"'{key}' is not a writable member of {target.GetType().Name}.");
    }

    static void Remove(object target, string key)
    {
        switch (target)
        {
            case IKeyedCollection collection: collection.ForgetKey(CollectionValues.Key(key)); return;
            case IDictionary<string, object?> dictionary: dictionary.Remove(key); return;
            case IDictionary dictionary: dictionary.Remove(key); return;
            case Array array: array.SetValue(Default(array.GetType().GetElementType()!), Index(key, array.Length)); return;
            case IList list: list.RemoveAt(Index(key, list.Count)); return;
        }
        var type = Property(target, key)?.PropertyType ?? Field(target, key)?.FieldType;
        if (type is not null) Write(target, key, Default(type));
    }

    static object? Default(Type type) => type.IsValueType ? Array.CreateInstance(type, 1).GetValue(0) : null;
    static PropertyInfo? Property(object target, string key) => target.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .FirstOrDefault(p => p.Name == key && p.GetIndexParameters().Length == 0);
    static FieldInfo? Field(object target, string key) => target.GetType().GetField(key, BindingFlags.Public | BindingFlags.Instance);
    static int Index(string key, int count) =>
        int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < count
            ? index : throw new ArgumentOutOfRangeException(nameof(key), "The collection index must already exist.");
}
