using System.Text.Json;
using System.Text.Json.Nodes;

namespace DotBlaze.Forms.Components;
using Component = global::DotBlaze.Schemas.Component;

/// <summary>One kind of builder item: a name, a label, an icon and a schema.</summary>
public sealed class Block
{
    Block(string name) { ArgumentException.ThrowIfNullOrWhiteSpace(name); Name = name; LabelText = System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z])([A-Z])", " $1"); LabelText = char.ToUpperInvariant(LabelText[0]) + LabelText[1..]; }
    public static Block Make(string name) => new(name);
    public string Name { get; }
    public string LabelText { get; private set; }
    public string? IconName { get; private set; }
    public IReadOnlyList<Component> Components { get; private set; } = [];
    public int ColumnCount { get; private set; } = 1;
    public int? MaximumItems { get; private set; }
    public Func<IReadOnlyDictionary<string, string>, string?>? ItemLabelResolver { get; private set; }
    public Block Label(string label) { LabelText = label; return this; }
    /// <summary>The item heading from its data, e.g. data => data["Content"].</summary>
    public Block Label(Func<IReadOnlyDictionary<string, string>, string?> label) { ItemLabelResolver = label; return this; }
    public Block Icon(string icon) { IconName = icon; return this; }
    public Block Schema(params Component[] components)
    {
        Components = components;
        if (Fields.Any(f => f is FileUpload || f.IsDisabled)) throw new InvalidOperationException("Builder blocks cannot contain file uploads or disabled fields.");
        if (Fields.Any(f => f.Name.StartsWith("__", StringComparison.Ordinal))) throw new InvalidOperationException("Block field names cannot start with __.");
        return this;
    }
    public Block Columns(int columns) { ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1); ArgumentOutOfRangeException.ThrowIfGreaterThan(columns, 12); ColumnCount = columns; return this; }
    public Block MaxItems(int count) { ArgumentOutOfRangeException.ThrowIfLessThan(count, 1); MaximumItems = count; return this; }
    public IReadOnlyList<Field> Fields => global::DotBlaze.Schemas.Schema.Make().Components(Components.ToArray()).Flatten().OfType<Field>().ToArray();
}

/// <summary>
/// A list of blocks of different kinds, chosen from an "Add to …" menu. Stored like Filament as a JSON array of
/// {"type": "block-name", "data": {...}} objects.
/// </summary>
public sealed class Builder : Field<Builder>, IItemsField
{
    /// <summary>The key of the block name in a builder's flat item rows.</summary>
    public const string TypeKey = "__type";
    Builder(string name) : base(name) { InputType = "builder"; DefaultValue = "[]"; }
    public static Builder Make(string name) => new(name);
    public IReadOnlyList<Block> BlockDefinitions { get; private set; } = [];
    public int MinimumItems { get; private set; }
    public int MaximumItems { get; private set; } = 100;
    public bool IsReorderable { get; private set; } = true;
    public bool IsCloneable { get; private set; }
    public bool IsDeletable { get; private set; } = true;
    public bool IsAddable { get; private set; } = true;
    public bool IsCollapsible { get; private set; } = true;
    public bool IsCollapsed { get; private set; }
    public bool HasBlockNumbers { get; private set; } = true;
    public bool HasBlockIcons { get; private set; } = true;
    string? addActionLabel;
    public string AddActionLabelText => addActionLabel ?? $"Add to {LabelText.ToLowerInvariant()}";
    public int ItemColumns => 1;
    public int GridColumns => 1;
    public Builder Blocks(params Block[] blocks)
    {
        if (blocks.Select(b => b.Name).Distinct().Count() != blocks.Length) throw new ArgumentException("Block names must be unique.");
        BlockDefinitions = blocks; return this;
    }
    public Builder MinItems(int count) { ArgumentOutOfRangeException.ThrowIfNegative(count); MinimumItems = count; return this; }
    public Builder MaxItems(int count) { ArgumentOutOfRangeException.ThrowIfLessThan(count, 1); ArgumentOutOfRangeException.ThrowIfGreaterThan(count, 1000); MaximumItems = count; return this; }
    public Builder Reorderable(bool enabled = true) { IsReorderable = enabled; return this; }
    public Builder Cloneable(bool enabled = true) { IsCloneable = enabled; return this; }
    public Builder Deletable(bool enabled = true) { IsDeletable = enabled; return this; }
    public Builder Addable(bool enabled = true) { IsAddable = enabled; return this; }
    public Builder Collapsible(bool enabled = true) { IsCollapsible = enabled; return this; }
    public Builder Collapsed(bool collapsed = true) { IsCollapsed = collapsed; if (collapsed) IsCollapsible = true; return this; }
    public Builder BlockNumbers(bool enabled = true) { HasBlockNumbers = enabled; return this; }
    public Builder BlockIcons(bool enabled = true) { HasBlockIcons = enabled; return this; }
    public Builder AddActionLabel(string label) { addActionLabel = label; return this; }

    public Block? FindBlock(string? name) => BlockDefinitions.FirstOrDefault(b => b.Name == name);
    public IReadOnlyList<Component> SchemaFor(IReadOnlyDictionary<string, string> row) => FindBlock(row.GetValueOrDefault(TypeKey))?.Components ?? [];
    public Dictionary<string, string> NewItem(string? block = null)
    {
        var definition = FindBlock(block) ?? throw new ArgumentException("Unknown block.");
        var row = definition.Fields.ToDictionary(f => f.Name, f => f.DefaultValue);
        row[TypeKey] = definition.Name;
        return row;
    }
    public string ItemLabel(IReadOnlyDictionary<string, string> row, int index)
    {
        var block = FindBlock(row.GetValueOrDefault(TypeKey));
        var label = block?.LabelText ?? "Unknown block";
        label = ItemsState.Label(block?.ItemLabelResolver, row, label);
        return HasBlockNumbers ? $"{label} {index + 1}" : label;
    }
    public override Type ItemValueType => typeof(JsonElement);
    public override bool IsEmpty(string value) => base.IsEmpty(value);

    /// <summary>Reads [{type, data}] into flat rows (data entries plus __type).</summary>
    public List<Dictionary<string, string>> ReadRows(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];
        using var document = JsonDocument.Parse(value, new JsonDocumentOptions { MaxDepth = 32 });
        if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() > 1000) throw new FormatException("Invalid builder items.");
        var rows = new List<Dictionary<string, string>>();
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String) throw new FormatException("Invalid builder item.");
            var row = new Dictionary<string, string>();
            if (item.TryGetProperty("data", out var data))
            {
                if (data.ValueKind == JsonValueKind.Object)
                {
                    foreach (var p in data.EnumerateObject()) if (!p.Name.StartsWith("__", StringComparison.Ordinal)) row[p.Name] = Repeater.Scalar(p.Value);
                }
                else if (data.ValueKind is not (JsonValueKind.Null or JsonValueKind.Array)) throw new FormatException("Invalid builder item data.");
            }
            row[TypeKey] = type.GetString()!;
            if (FindBlock(row[TypeKey]) is { } block) SplitCoordinates.Hydrate(block.Fields, row, missingOnly: true);
            rows.Add(row);
        }
        return rows;
    }
    public string WriteRows(IEnumerable<Dictionary<string, string>> rows) => Write(rows);
    /// <summary>Flat rows as [{type, data}].</summary>
    public static string Write(IEnumerable<Dictionary<string, string>> rows)
    {
        var array = new JsonArray();
        foreach (var row in rows)
        {
            var data = new JsonObject();
            foreach (var (key, value) in row) if (!key.StartsWith("__", StringComparison.Ordinal)) data[key] = value;
            array.Add(new JsonObject { ["type"] = row.GetValueOrDefault(TypeKey, ""), ["data"] = data });
        }
        return array.ToJsonString();
    }
    public override string? Validate(string value, IReadOnlyDictionary<string, string> state)
    {
        var counts = new Dictionary<string, int>();
        return ItemsState.ValidateRows(this, value, IsRequired, (i, row) =>
        {
            var block = FindBlock(row.GetValueOrDefault(TypeKey));
            if (block is null) return $"Item {i + 1}: choose an available block.";
            counts[block.Name] = counts.GetValueOrDefault(block.Name) + 1;
            return block.MaximumItems is { } max && counts[block.Name] > max ? $"Add at most {max} {block.LabelText} blocks." : null;
        }) ?? base.Validate(value, state);
    }
    public override async Task<string?> ValidateAsync(string value, IReadOnlyDictionary<string, string> state) =>
        await base.ValidateAsync(value, state) ?? await ItemsState.ValidateRowsAsync(this, value);
    public override string ReadValue(object? value) => value switch
    {
        null => "[]",
        string text => text.Length == 0 ? "[]" : text,
        JsonElement element => element.GetRawText(),
        _ => JsonSerializer.Serialize(value)
    };
    public override object? ConvertValue(string value, Type type)
    {
        var items = ReadRows(value).Select(row =>
        {
            var block = FindBlock(row[TypeKey]) ?? throw new FormatException("Unknown block.");
            return new Dictionary<string, object?> { ["type"] = block.Name, ["data"] = ItemsState.Clean(row, block.Components, null) };
        }).ToArray();
        var json = JsonSerializer.Serialize(items);
        var target = Nullable.GetUnderlyingType(type) ?? type;
        return target == typeof(string) ? json : JsonSerializer.Deserialize(json, type);
    }
}
