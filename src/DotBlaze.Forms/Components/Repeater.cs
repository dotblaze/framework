using System.Text.Json;
using DotBlaze.Support;

namespace DotBlaze.Forms.Components;
using Component = global::DotBlaze.Schemas.Component;

/// <summary>
/// A field holding a list of items, each rendered with a schema: <see cref="Repeater"/> and <see cref="Builder"/>.
/// While a form is edited, items are kept as flat string rows (a builder row also has a "__type" key).
/// </summary>
public interface IItemsField
{
    string Name { get; }
    string LabelText { get; }
    bool IsDisabled { get; }
    string DefaultValue { get; }
    Func<IReadOnlyDictionary<string, string>, bool> IsVisible { get; }
    int MinimumItems { get; }
    int MaximumItems { get; }
    bool IsReorderable { get; }
    bool IsCloneable { get; }
    bool IsDeletable { get; }
    bool IsAddable { get; }
    bool IsCollapsible { get; }
    bool IsCollapsed { get; }
    string AddActionLabelText { get; }
    /// <summary>Columns of each item's schema grid.</summary>
    int ItemColumns { get; }
    /// <summary>Columns of the grid the items themselves are laid out in.</summary>
    int GridColumns { get; }
    List<Dictionary<string, string>> ReadRows(string value);
    string WriteRows(IEnumerable<Dictionary<string, string>> rows);
    IReadOnlyList<Component> SchemaFor(IReadOnlyDictionary<string, string> row);
    IReadOnlyList<Field> FieldsFor(IReadOnlyDictionary<string, string> row) => global::DotBlaze.Schemas.Schema.Make().Components(SchemaFor(row).ToArray()).Flatten().OfType<Field>().ToArray();
    Dictionary<string, string> NewItem(string? block = null);
    /// <summary>The heading of an item: the item label closure, else "Item n" (or the block label).</summary>
    string ItemLabel(IReadOnlyDictionary<string, string> row, int index);
}

/// <summary>Helpers for item rows shared by repeaters and builders.</summary>
public static class ItemsState
{
    /// <summary>Serializes rows as their field stores them: builder rows (with __type) as [{type, data}], others as objects.</summary>
    public static string Write(IReadOnlyList<Dictionary<string, string>> rows) =>
        rows.Any(r => r.ContainsKey(Builder.TypeKey)) ? Builder.Write(rows) : JsonSerializer.Serialize(rows);

    /// <summary>A row with only the declared, visible fields, converted to JSON-friendly values (or to the element type's properties).</summary>
    internal static Dictionary<string, object?> Clean(IReadOnlyDictionary<string, string> row, IReadOnlyList<Component> schema, Type? elementType)
    {
        var definition = global::DotBlaze.Schemas.Schema.Make().Components(schema.ToArray());
        var values = new Dictionary<string, string>(row);
        SplitCoordinates.Apply(definition, values);
        return definition.Visible(values).OfType<Field>().Where(f => f.IsDehydrated && !SplitCoordinates.IsSplit(f)).ToDictionary(f => f.Name, f =>
        {
            if (f is FileUpload || f.IsDisabled) throw new InvalidOperationException("Repeater items cannot contain file uploads or disabled fields.");
            var property = elementType?.GetProperty(f.Name);
            if (elementType is not null && property?.SetMethod?.IsPublic != true) throw new InvalidOperationException($"Repeater item property {f.Name} must be writable.");
            return f.ConvertValue(values.GetValueOrDefault(f.Name, f.DefaultValue), property?.PropertyType ?? f.ItemValueType);
        });
    }

    internal static string? ValidateRows(IItemsField field, string value, bool required, Func<int, IReadOnlyDictionary<string, string>, string?>? extra = null)
    {
        try
        {
            var rows = field.ReadRows(value);
            var min = Math.Max(field.MinimumItems, required ? 1 : 0);
            if (rows.Count < min || rows.Count > field.MaximumItems) return $"{field.LabelText} requires {min} to {field.MaximumItems} items.";
            for (var i = 0; i < rows.Count; i++)
            {
                if (extra?.Invoke(i, rows[i]) is { } problem) return problem;
                var schema = global::DotBlaze.Schemas.Schema.Make().Components(field.SchemaFor(rows[i]).ToArray());
                SplitCoordinates.Apply(schema, rows[i]);
                foreach (var child in schema.Visible(rows[i]).OfType<Field>())
                    if (child.Validate(rows[i].GetValueOrDefault(child.Name, child.DefaultValue), rows[i]) is { } error) return $"Item {i + 1}: {error}";
            }
            return null;
        }
        catch (Exception e) when (e is JsonException or FormatException or ArgumentException) { return "Enter a valid list of items."; }
    }

    /// <summary>The database rules (unique, exists, async custom rules) of the item fields, for rows that passed <see cref="ValidateRows"/>.</summary>
    internal static async Task<string?> ValidateRowsAsync(IItemsField field, string value)
    {
        var rows = field.ReadRows(value);
        // Items of a relationship are records of their own: unique(ignoreRecord: true) must skip the item, not its owner.
        var related = field is Repeater { RelationshipName: not null } repeater ? await FormContext.Related(repeater) : null;
        for (var i = 0; i < rows.Count; i++)
        {
            using var context = related is null ? null : FormContext.Enter(related.GetValueOrDefault(rows[i].GetValueOrDefault("__key", "")));
            var schema = global::DotBlaze.Schemas.Schema.Make().Components(field.SchemaFor(rows[i]).ToArray());
            SplitCoordinates.Apply(schema, rows[i]);
            foreach (var child in schema.Visible(rows[i]).OfType<Field>())
                if (await child.ValidateAsync(rows[i].GetValueOrDefault(child.Name, child.DefaultValue), rows[i]) is { } error) return $"Item {i + 1}: {error}";
        }
        return null;
    }

    internal static string Label(Func<IReadOnlyDictionary<string, string>, string?>? label, IReadOnlyDictionary<string, string> row, string fallback)
    {
        try { return label?.Invoke(row) is { Length: > 0 } text ? text : fallback; }
        catch (Exception e) when (e is FormatException or KeyNotFoundException or InvalidOperationException) { return fallback; }
    }
}

/// <summary>A list of items sharing one schema, stored as a JSON array of objects (or saved to a has-many relationship).</summary>
public sealed class Repeater : Field<Repeater>, IItemsField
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
    public bool IsDeletable { get; private set; } = true;
    public bool IsAddable { get; private set; } = true;
    public bool IsCollapsible { get; private set; }
    public bool IsCollapsed { get; private set; }
    public string AddActionLabelText { get; private set; } = "Add item";
    public int ItemColumns { get; private set; } = 1;
    public int GridColumns { get; private set; } = 1;
    public Func<IReadOnlyDictionary<string, string>, string?>? ItemLabelResolver { get; private set; }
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
    public Repeater Deletable(bool enabled = true) { IsDeletable = enabled; return this; }
    public Repeater Addable(bool enabled = true) { IsAddable = enabled; return this; }
    /// <summary>Items get a collapse button in their header; collapsed(true) starts them collapsed.</summary>
    public Repeater Collapsible(bool enabled = true) { IsCollapsible = enabled; return this; }
    public Repeater Collapsed(bool collapsed = true) { IsCollapsed = collapsed; if (collapsed) IsCollapsible = true; return this; }
    public Repeater AddActionLabel(string label) { AddActionLabelText = label; return this; }
    /// <summary>The heading of each item from its state, e.g. row => row["Label"].</summary>
    public Repeater ItemLabel(Func<IReadOnlyDictionary<string, string>, string?> label) { ItemLabelResolver = label; return this; }
    /// <summary>Lays the items out in a grid with this many columns.</summary>
    public Repeater Grid(int columns) { ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1); ArgumentOutOfRangeException.ThrowIfGreaterThan(columns, 4); GridColumns = columns; return this; }
    /// <summary>Columns of each item's own schema grid.</summary>
    public Repeater Columns(int columns) { ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1); ArgumentOutOfRangeException.ThrowIfGreaterThan(columns, 12); ItemColumns = columns; return this; }
    public IReadOnlyList<Field> ItemFields => global::DotBlaze.Schemas.Schema.Make().Components(ItemSchema.ToArray()).Flatten().OfType<Field>().ToArray();
    public Dictionary<string, string> NewItem() => ItemFields.ToDictionary(f => f.Name, f => f.DefaultValue);
    Dictionary<string, string> IItemsField.NewItem(string? block) => NewItem();
    public List<Dictionary<string, string>> ReadRows(string value)
    {
        var rows = ReadItems(value);
        var fields = ItemFields;
        foreach (var row in rows) SplitCoordinates.Hydrate(fields, row, missingOnly: true);
        return rows;
    }
    public string WriteRows(IEnumerable<Dictionary<string, string>> rows) => JsonSerializer.Serialize(rows);
    public IReadOnlyList<Component> SchemaFor(IReadOnlyDictionary<string, string> row) => ItemSchema;
    public string ItemLabel(IReadOnlyDictionary<string, string> row, int index) => ItemsState.Label(ItemLabelResolver, row, $"Item {index + 1}");
    public override Type ItemValueType => typeof(System.Text.Json.JsonElement);
    public static List<Dictionary<string, string>> ReadItems(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
        if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() > 1000) throw new FormatException("Invalid repeater items.");
        return document.RootElement.EnumerateArray().Select(row => row.ValueKind == JsonValueKind.Object
            ? row.EnumerateObject().ToDictionary(p => p.Name, p => Scalar(p.Value))
            : throw new FormatException("Invalid repeater item.")).ToList();
    }
    internal static string Scalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!, JsonValueKind.Null => "", JsonValueKind.True => "true", JsonValueKind.False => "false",
        JsonValueKind.Number or JsonValueKind.Array or JsonValueKind.Object => value.GetRawText(),
        _ => throw new FormatException("Repeater fields must be scalar values or nested arrays.")
    };
    public override string? Validate(string value, IReadOnlyDictionary<string, string> state) =>
        ItemsState.ValidateRows(this, value, IsRequired) ?? base.Validate(value, state);
    public override async Task<string?> ValidateAsync(string value, IReadOnlyDictionary<string, string> state) =>
        await base.ValidateAsync(value, state) ?? await ItemsState.ValidateRowsAsync(this, value);
    public override string ReadValue(object? value) => value is string text ? text : JsonSerializer.Serialize(value ?? new object[0]);
    public override object? ConvertValue(string value, Type type)
    {
        var rows = ReadRows(value);
        var target = Nullable.GetUnderlyingType(type) ?? type;
        var json = target == typeof(string) || target == typeof(JsonElement);
        var elementType = json ? null : type.IsArray ? type.GetElementType() : type.GetGenericArguments().SingleOrDefault();
        if (!json && elementType is null) throw new InvalidOperationException("A repeater needs a JSON string, array, or List<T> property.");
        var clean = JsonSerializer.Serialize(rows.Select(row => ItemsState.Clean(row, ItemSchema, elementType)).ToArray());
        return target == typeof(string) ? clean : target == typeof(JsonElement) ? JsonSerializer.Deserialize<JsonElement>(clean) : JsonSerializer.Deserialize(clean, type);
    }
}
