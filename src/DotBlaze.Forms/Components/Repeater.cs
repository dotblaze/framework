using System.Text.Json;
using DotBlaze.Support;

namespace DotBlaze.Forms.Components;
using Component = global::DotBlaze.Schemas.Component;

public sealed class Repeater : Field<Repeater>
{
    Repeater(string name) : base(name) { InputType = "repeater"; DefaultValue = "[]"; }
    public static Repeater Make(string name) => new(name);
    public IReadOnlyList<Component> ItemSchema { get; private set; } = [];
    public string? RelationshipName { get; private set; }
    public string? OrderColumnName { get; private set; }
    public Repeater Relationship(string? name = null) { RelationshipName = name ?? Name; return this; }
    public Repeater OrderColumn(string name) { OrderColumnName = name; return this; }
    public int MinimumItems { get; private set; }
    public int MaximumItems { get; private set; } = 100;
    public bool IsReorderable { get; private set; } = true;
    public bool IsCloneable { get; private set; }
    public Repeater Schema(params Component[] fields)
    {
        ItemSchema = fields;
        if (ItemFields.Any(f => f is FileUpload || f.IsDisabled)) throw new InvalidOperationException("Repeater items cannot contain file uploads or disabled fields.");
        return this;
    }
    public Repeater MinItems(int count) { ArgumentOutOfRangeException.ThrowIfNegative(count); MinimumItems = count; return this; }
    public Repeater MaxItems(int count) { ArgumentOutOfRangeException.ThrowIfLessThan(count, 1); ArgumentOutOfRangeException.ThrowIfGreaterThan(count, 1000); MaximumItems = count; return this; }
    public Repeater DefaultItems(int count) { ArgumentOutOfRangeException.ThrowIfNegative(count); DefaultValue = JsonSerializer.Serialize(Enumerable.Range(0, count).Select(_ => NewItem())); return this; }
    public Repeater Reorderable(bool enabled = true) { IsReorderable = enabled; return this; }
    public Repeater Cloneable(bool enabled = true) { IsCloneable = enabled; return this; }
    public IReadOnlyList<Field> ItemFields => global::DotBlaze.Schemas.Schema.Make().Components(ItemSchema.ToArray()).Flatten().OfType<Field>().ToArray();
    public Dictionary<string, string> NewItem() => ItemFields.ToDictionary(f => f.Name, f => f.DefaultValue);
    public static List<Dictionary<string, string>> ReadItems(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
        if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() > 1000) throw new FormatException("Invalid repeater items.");
        return document.RootElement.EnumerateArray().Select(row => row.ValueKind == JsonValueKind.Object
            ? row.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.ValueKind switch
            { JsonValueKind.String => p.Value.GetString()!, JsonValueKind.Null => "", JsonValueKind.True => "true", JsonValueKind.False => "false", JsonValueKind.Number or JsonValueKind.Array => p.Value.GetRawText(), _ => throw new FormatException("Repeater fields must be scalar values or nested arrays.") })
            : throw new FormatException("Invalid repeater item.")).ToList();
    }
    public override string? Validate(string value, IReadOnlyDictionary<string, string> state)
    {
        try
        {
            var rows = ReadItems(value);
            if (rows.Count < Math.Max(MinimumItems, IsRequired ? 1 : 0) || rows.Count > MaximumItems) return $"{LabelText} requires {Math.Max(MinimumItems, IsRequired ? 1 : 0)} to {MaximumItems} items.";
            for (var i = 0; i < rows.Count; i++)
                foreach (var field in global::DotBlaze.Schemas.Schema.Make().Components(ItemSchema.ToArray()).Visible(rows[i]).OfType<Field>())
                    if (field.Validate(rows[i].GetValueOrDefault(field.Name, ""), rows[i]) is { } error) return $"Item {i + 1}: {error}";
            return base.Validate(value, state);
        }
        catch (Exception e) when (e is JsonException or FormatException or ArgumentException) { return "Enter a valid list of items."; }
    }
    public override string ReadValue(object? value) => value is string text ? text : JsonSerializer.Serialize(value ?? new object[0]);
    public override object? ConvertValue(string value, Type type)
    {
        var rows = ReadItems(value);
        var elementType = type == typeof(string) ? null : type.IsArray ? type.GetElementType() : type.GetGenericArguments().SingleOrDefault();
        if (type != typeof(string) && elementType is null) throw new InvalidOperationException("A repeater needs a JSON string, array, or List<T> property.");
        var clean = rows.Select(row => global::DotBlaze.Schemas.Schema.Make().Components(ItemSchema.ToArray()).Visible(row).OfType<Field>().ToDictionary(f => f.Name, f =>
        {
            if (f is FileUpload || f.IsDisabled) throw new InvalidOperationException("Repeater items cannot contain file uploads or disabled fields.");
            var property = elementType?.GetProperty(f.Name);
            if (elementType is not null && property?.SetMethod?.IsPublic != true) throw new InvalidOperationException($"Repeater item property {f.Name} must be writable.");
            var fieldType = property?.PropertyType ?? (f is Repeater ? typeof(string) : f.InputType == "number" ? typeof(decimal?) : f.InputType == "checkbox" ? typeof(bool) : typeof(string));
            var converted = f.ConvertValue(row.GetValueOrDefault(f.Name, f.DefaultValue), fieldType);
            return f is Repeater && elementType is null ? JsonSerializer.Deserialize<JsonElement>((string)converted!) : converted;
        })).ToArray();
        var json = JsonSerializer.Serialize(clean);
        return type == typeof(string) ? json : JsonSerializer.Deserialize(json, type);
    }
}
