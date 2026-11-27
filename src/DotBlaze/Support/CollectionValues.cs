using System.Collections;
using System.Globalization;
using System.Text.Json;

namespace DotBlaze.Support;

internal interface IKeyedCollection
{
    IEnumerable<KeyValuePair<object, object?>> UntypedPairs();
    void PutValue(object key, object? value);
    void ForgetKey(object key);
}

/// <summary>PHP array keys and comparison rules, shared by eager and lazy collections.</summary>
internal static class CollectionValues
{
    internal static IEnumerable<object?> KeyList(object[]? keys) =>
        keys is [IEnumerable sequence] && keys[0] is not string ? sequence.Cast<object?>() : keys ?? [];

    internal static object Key(object? key)
    {
        if (key is null) return "";
        if (key is bool boolean) return boolean ? 1 : 0;
        if (key is string text)
            return long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                && number.ToString(CultureInfo.InvariantCulture) == text ? IntegerKey(number) : text;
        if (IsNumber(key)) return IntegerKey(checked((long)Convert.ToDecimal(key, CultureInfo.InvariantCulture)));
        return Convert.ToString(key, CultureInfo.InvariantCulture) ?? "";
    }

    static object IntegerKey(long value) => value is >= int.MinValue and <= int.MaxValue ? (object)(int)value : value;
    internal static bool NumericKey(object key) => key is int or long;
    internal static bool IsNumber(object? value) => value is byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal;
    internal static bool Truth(object? value) => value switch
    {
        null => false,
        bool b => b,
        string s => s.Length != 0 && s != "0",
        _ when IsNumber(value) => Convert.ToDouble(value, CultureInfo.InvariantCulture) != 0,
        IKeyedCollection c => c.UntypedPairs().Any(),
        ICollection c => c.Count != 0,
        _ => true,
    };

    internal static bool Equal(object? a, object? b, bool strict = false)
    {
        if (ReferenceEquals(a, b)) return true;
        if (strict)
        {
            if (a is null || b is null) return false;
            if (IsInteger(a) && IsInteger(b)) return Number(a) == Number(b);
            if (IsArray(a) && IsArray(b))
                return Pairs(a).SequenceEqual(Pairs(b), PairComparer.Strict);
            if (a.GetType() != b.GetType()) return false;
            if (a is string || a.GetType().IsValueType) return a.Equals(b);
            return false;
        }
        if (a is bool || b is bool) return Truth(a) == Truth(b);
        if (a is null || b is null)
        {
            var other = a ?? b;
            return other is string s ? s.Length == 0 : !Truth(other);
        }
        if (IsArray(a) || IsArray(b))
        {
            if (!IsArray(a) || !IsArray(b)) return false;
            var left = Pairs(a).ToArray();
            var right = Pairs(b).ToDictionary(p => p.Key, p => p.Value);
            return left.Length == right.Count && left.All(p => right.TryGetValue(p.Key, out var v) && Equal(p.Value, v));
        }
        if (IsNumeric(a) && IsNumeric(b)) return Number(a) == Number(b);
        if (a is string || b is string)
        {
            if (!(a is string || IsNumber(a)) || !(b is string || IsNumber(b))) return false;
            return Text(a) == Text(b);
        }
        if (a.GetType() != b.GetType()) return false;
        if (a.Equals(b)) return true;
        if (!a.GetType().IsValueType)
        {
            var properties = a.GetType().GetProperties().Where(p => p.CanRead && p.GetIndexParameters().Length == 0).ToArray();
            return properties.Length > 0 && properties.All(p => Equal(p.GetValue(a), p.GetValue(b)));
        }
        return false;
    }

    static bool IsInteger(object value) => IsNumber(value) && value is not float and not double and not decimal;
    static bool IsNumeric(object value) => IsNumber(value) || value is string s &&
        decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
    internal static decimal Number(object? value) => value is null ? 0 : Convert.ToDecimal(value, CultureInfo.InvariantCulture);
    internal static string Text(object? value) => value switch
    {
        null or false => "",
        true => "1",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
    };
    internal static int Compare(object? a, object? b)
    {
        if (Equal(a, b)) return 0;
        if (a is bool || b is bool || a is null || b is null) return Truth(a).CompareTo(Truth(b));
        if (IsNumeric(a) && IsNumeric(b)) return Number(a).CompareTo(Number(b));
        if (a is IComparable comparable && a.GetType() == b.GetType()) return comparable.CompareTo(b);
        return StringComparer.Ordinal.Compare(Text(a), Text(b));
    }
    internal static readonly IComparer<object?> Comparer = System.Collections.Generic.Comparer<object?>.Create(Compare);
    internal static bool Test(object? a, string op, object? b) => op switch
    {
        "=" or "==" => Equal(a, b),
        "===" => Equal(a, b, true),
        "!=" or "<>" => !Equal(a, b),
        "!==" => !Equal(a, b, true),
        "<" => Compare(a, b) < 0,
        ">" => Compare(a, b) > 0,
        "<=" => Compare(a, b) <= 0,
        ">=" => Compare(a, b) >= 0,
        "<=>" => Compare(a, b) != 0,
        _ => throw new ArgumentException($"Unknown comparison operator '{op}'.", nameof(op)),
    };
    internal static bool IsArray(object? value) => value is IKeyedCollection or IDictionary or IList || value is Array;

    internal static IEnumerable<KeyValuePair<object, object?>> Pairs(object? source)
    {
        if (source is IKeyedCollection collection)
        {
            foreach (var p in collection.UntypedPairs()) yield return p;
        }
        else if (source is IModel model)
        {
            foreach (var p in Pairs(JsonSerializer.SerializeToElement(model, model.GetType(), ModelJson.Options))) yield return p;
        }
        else if (source is IDictionary dictionary)
        {
            foreach (DictionaryEntry p in dictionary) yield return new(Key(p.Key), p.Value);
        }
        else if (source is JsonElement json)
        {
            if (json.ValueKind == JsonValueKind.Object)
                foreach (var p in json.EnumerateObject()) yield return new(Key(p.Name), JsonValue(p.Value));
            else if (json.ValueKind == JsonValueKind.Array)
            {
                var i = 0;
                foreach (var item in json.EnumerateArray()) yield return new(i++, JsonValue(item));
            }
            else if (json.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined) yield return new(0, JsonValue(json));
        }
        else if (source is IEnumerable sequence && source is not string)
        {
            var i = 0;
            foreach (var item in sequence) yield return new(i++, item);
        }
        else if (source is not null)
        {
            if (!source.GetType().IsValueType && source is not string)
            {
                foreach (var p in source.GetType().GetProperties().Where(p => p.CanRead && p.GetIndexParameters().Length == 0))
                    yield return new(p.Name, p.GetValue(source));
                foreach (var f in source.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                    yield return new(f.Name, f.GetValue(source));
            }
            else yield return new(0, source);
        }
    }

    internal static object? JsonValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => value.EnumerateObject().ToDictionary(p => p.Name, p => JsonValue(p.Value)),
        JsonValueKind.Array => value.EnumerateArray().Select(JsonValue).ToArray(),
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number => value.TryGetInt64(out var n) ? IntegerKey(n) : value.GetDecimal(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null,
    };

    internal static object? ArrayValue(object? value) => value switch
    {
        IModel model => JsonValue(JsonSerializer.SerializeToElement(model, model.GetType(), ModelJson.Options)),
        IKeyedCollection c => Array(c.UntypedPairs(), true),
        IDictionary d => Array(Pairs(d), true),
        IEnumerable e when value is not string => e.Cast<object?>().Select(ArrayValue).ToArray(),
        _ => value,
    };
    internal static object Array(IEnumerable<KeyValuePair<object, object?>> source, bool recursive)
    {
        var keyed = new OrderedDictionary<object, object?>();
        foreach (var pair in source) keyed[Key(pair.Key)] = pair.Value;
        var pairs = keyed.ToArray();
        object? Value(object? v) => recursive ? ArrayValue(v) : v;
        return pairs.Select((p, i) => Equals(p.Key, i)).All(x => x)
            ? pairs.Select(p => Value(p.Value)).ToArray()
            : pairs.ToDictionary(p => Text(p.Key), p => Value(p.Value));
    }

    sealed class PairComparer : IEqualityComparer<KeyValuePair<object, object?>>
    {
        internal static readonly PairComparer Strict = new();
        public bool Equals(KeyValuePair<object, object?> a, KeyValuePair<object, object?> b) =>
            object.Equals(a.Key, b.Key) && Equal(a.Value, b.Value, true);
        public int GetHashCode(KeyValuePair<object, object?> pair) => pair.Key.GetHashCode();
    }
}

public sealed class ItemNotFoundException : InvalidOperationException
{
    public ItemNotFoundException() : base("No items matched the collection query.") { }
}

public sealed class MultipleItemsFoundException(int count) : InvalidOperationException($"Expected one item, but found {count}.")
{
    public int Count { get; } = count;
}
