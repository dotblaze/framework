using System.Collections;
using System.Text.Json;
using System.Text.Json.Nodes;
using DotBlaze.Support;

namespace DotBlaze.Forms.Components;

/// <summary>
/// How list and object fields keep their state: a JSON array of strings (["a","b"]) or a JSON object of strings
/// ({"key":"value"}). These helpers read model values into that state and convert it back to the property type.
/// </summary>
public static class FieldState
{
    static readonly JsonSerializerOptions Options = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static List<string> ReadList(string value, string? separator = null)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];
        var text = value.Trim();
        if (!text.StartsWith('['))
            return separator is null ? throw new FormatException("Expected a JSON array.") : text.Split(separator).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 4 });
        if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() > 1000) throw new FormatException("Expected a JSON array.");
        return document.RootElement.EnumerateArray().Select(e => e.ValueKind switch
        {
            JsonValueKind.String => e.GetString()!,
            JsonValueKind.Number => e.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => throw new FormatException("List items must be scalar values.")
        }).ToList();
    }
    public static string WriteList(IEnumerable<string> values) => JsonSerializer.Serialize(values, Options);

    /// <summary>A model value (array, list, JSON text or separated text) as JSON array state.</summary>
    public static string FromList(object? value, string? separator = null) => value switch
    {
        null => "[]",
        string text when text.TrimStart().StartsWith('[') => WriteList(ReadList(text)),
        string text => WriteList(separator is null ? (text.Length == 0 ? [] : [text]) : ReadList(text, separator)),
        JsonElement element when element.ValueKind == JsonValueKind.Array => WriteList(ReadList(element.GetRawText())),
        IEnumerable items => WriteList(items.Cast<object?>().Select(PropertyPath.Format)),
        _ => WriteList([PropertyPath.Format(value)])
    };

    /// <summary>JSON array state as the property type: string (JSON, or joined with the separator), arrays, lists and sets.</summary>
    public static object? ToList(string value, Type type, string? separator = null)
    {
        var items = ReadList(value, separator);
        if (type == typeof(string)) return separator is null ? WriteList(items) : string.Join(separator, items);
        if (type == typeof(JsonElement) || type == typeof(JsonElement?)) return JsonSerializer.SerializeToElement(items);
        var element = type.IsArray ? type.GetElementType()! : type.IsGenericType ? type.GetGenericArguments()[0] : typeof(string);
        var converted = items.Select(i => PropertyPath.Convert(i, element)).ToList();
        if (type.IsArray)
        {
            var array = Array.CreateInstance(element, converted.Count);
            for (var i = 0; i < converted.Count; i++) array.SetValue(converted[i], i);
            return array;
        }
        var target = type.IsInterface ? typeof(List<>).MakeGenericType(element) : type;
        var list = Activator.CreateInstance(target) ?? throw new InvalidCastException();
        var add = target.GetMethod("Add", [element]) ?? throw new InvalidCastException($"{type.Name} cannot hold list state.");
        foreach (var item in converted) add.Invoke(list, [item]);
        return list;
    }

    public static List<KeyValuePair<string, string>> ReadObject(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];
        using var document = JsonDocument.Parse(value, new JsonDocumentOptions { MaxDepth = 4 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new FormatException("Expected a JSON object.");
        var pairs = document.RootElement.EnumerateObject().Select(p => new KeyValuePair<string, string>(p.Name, p.Value.ValueKind switch
        {
            JsonValueKind.String => p.Value.GetString()!,
            JsonValueKind.Null => "",
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => p.Value.GetRawText(),
            _ => throw new FormatException("Values must be scalar.")
        })).ToList();
        return pairs.Count > 1000 ? throw new FormatException("Too many entries.") : pairs;
    }
    public static string WriteObject(IEnumerable<KeyValuePair<string, string>> pairs)
    {
        var node = new JsonObject();
        foreach (var (key, value) in pairs) node[key] = value;
        return node.ToJsonString(Options);
    }
    public static string FromObject(object? value) => value switch
    {
        null => "{}",
        string text => string.IsNullOrWhiteSpace(text) ? "{}" : WriteObject(ReadObject(text)),
        JsonElement element => WriteObject(ReadObject(element.GetRawText())),
        IDictionary dictionary => WriteObject(dictionary.Keys.Cast<object>().Select(k => new KeyValuePair<string, string>(PropertyPath.Format(k), PropertyPath.Format(dictionary[k])))),
        _ => throw new InvalidCastException("Key-value fields need a JSON string or dictionary property.")
    };
    public static object? ToObject(string value, Type type)
    {
        var pairs = ReadObject(value);
        if (type == typeof(string)) return WriteObject(pairs);
        if (type == typeof(JsonElement)) return JsonSerializer.SerializeToElement(pairs.ToDictionary(p => p.Key, p => p.Value));
        var target = type.IsInterface ? typeof(Dictionary<string, string>) : type;
        if (Activator.CreateInstance(target) is not IDictionary dictionary) throw new InvalidCastException($"{type.Name} cannot hold key-value state.");
        var valueType = target.IsGenericType ? target.GetGenericArguments()[1] : typeof(string);
        foreach (var (key, item) in pairs) dictionary[key] = PropertyPath.Convert(item, valueType);
        return dictionary;
    }
}
