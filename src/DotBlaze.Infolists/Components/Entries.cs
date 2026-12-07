using System.Text.Json;
using DotBlaze.Support;

namespace DotBlaze.Infolists.Components;
using Component = global::DotBlaze.Schemas.Component;
using SchemaGuard = global::DotBlaze.Schemas.Components.SchemaGuard;

/// <summary>An icon for the value: <c>Boolean()</c> shows a check or an x, or map values to icons and colors.</summary>
public sealed class IconEntry : Entry<IconEntry>
{
    IconEntry(string name) : base(name) { }
    Func<object?, string?>? iconResolver, colorResolver;
    public bool IsBoolean { get; private set; }
    public string TrueIconName { get; private set; } = "heroicon-o-check-circle";
    public string FalseIconName { get; private set; } = "heroicon-o-x-circle";
    public string TrueColorName { get; private set; } = "success";
    public string FalseColorName { get; private set; } = "danger";
    public string SizeName { get; private set; } = "lg";
    public static IconEntry Make(string name) => new(name);
    public IconEntry Boolean(bool boolean = true) { IsBoolean = boolean; return this; }
    public IconEntry TrueIcon(string icon) { TrueIconName = icon; IsBoolean = true; return this; }
    public IconEntry FalseIcon(string icon) { FalseIconName = icon; IsBoolean = true; return this; }
    public IconEntry TrueColor(string color) { TrueColorName = SchemaGuard.Color(color); IsBoolean = true; return this; }
    public IconEntry FalseColor(string color) { FalseColorName = SchemaGuard.Color(color); IsBoolean = true; return this; }
    public IconEntry Icon(string icon) => Icon(_ => icon);
    /// <summary>The icon for a value: <c>.Icon(state =&gt; state is "draft" ? "heroicon-o-pencil" : "heroicon-o-check")</c>.</summary>
    public IconEntry Icon(Func<object?, string?> icon) { iconResolver = icon; return this; }
    public IconEntry Color(string color) { SchemaGuard.Color(color); return Color(_ => color); }
    public IconEntry Color(Func<object?, string?> color) { colorResolver = color; return this; }
    /// <summary>xs, sm, md, lg (default), xl or 2xl.</summary>
    public IconEntry Size(string size) { SizeName = SchemaGuard.OneOf(size, nameof(size), "xs", "sm", "md", "lg", "xl", "2xl"); return this; }

    public static bool? AsBoolean(object? state) => state switch
    {
        bool b => b, null => null,
        string s when s is "true" or "1" or "on" or "yes" => true,
        string s when s is "false" or "0" or "off" or "no" or "" => false,
        IConvertible c when state is int or long or short or byte or decimal or double or float => Convert.ToDecimal(c) != 0,
        _ => null
    };
    /// <summary>The icon and color for one value (null icon: nothing to show).</summary>
    public (string? Icon, string? Color) Resolve(object? state)
    {
        if (IsBoolean)
        {
            var value = AsBoolean(state);
            if (value is null) return (null, null);
            return (value.Value ? TrueIconName : FalseIconName, colorResolver?.Invoke(state) ?? (value.Value ? TrueColorName : FalseColorName));
        }
        var color = colorResolver?.Invoke(state);
        return (iconResolver?.Invoke(state), color is null ? null : SchemaGuard.Color(color));
    }
}

/// <summary>Images from URLs or stored paths (resolved with the disk's URL), circular or square, stacked for lists.</summary>
public sealed class ImageEntry : Entry<ImageEntry>
{
    ImageEntry(string name) : base(name) { }
    public string? DiskName { get; private set; }
    public bool IsCircular { get; private set; }
    public bool IsSquare { get; private set; }
    public bool IsStacked { get; private set; }
    public int? ImageLimit { get; private set; }
    public bool ShowsRemainingCount { get; private set; }
    public string? WidthValue { get; private set; }
    public string HeightValue { get; private set; } = "8rem";
    public string? DefaultUrl { get; private set; }
    public static ImageEntry Make(string name) => new(name);
    /// <summary>The storage disk of stored paths (the default disk when not set).</summary>
    public ImageEntry Disk(string disk) { DiskName = disk; return this; }
    public ImageEntry Circular(bool circular = true) { IsCircular = circular; return this; }
    public ImageEntry Square(bool square = true) { IsSquare = square; return this; }
    /// <summary>Overlapping images for lists (avatars).</summary>
    public ImageEntry Stacked(bool stacked = true) { IsStacked = stacked; return this; }
    public ImageEntry Limit(int images) { ArgumentOutOfRangeException.ThrowIfLessThan(images, 1); ImageLimit = images; return this; }
    /// <summary>Shows "+N" after the limited images.</summary>
    public ImageEntry LimitedRemainingText(bool show = true) { ShowsRemainingCount = show; return this; }
    public ImageEntry ImageHeight(string height) { HeightValue = Length(height); return this; }
    public ImageEntry ImageWidth(string width) { WidthValue = Length(width); return this; }
    public ImageEntry ImageSize(string size) { HeightValue = Length(size); WidthValue = HeightValue; return this; }
    /// <summary>The image shown when the value is empty.</summary>
    public ImageEntry DefaultImageUrl(string url) { DefaultUrl = url; return this; }
    /// <summary>The paths or URLs of the value: a single string, a list, or a JSON array of strings.</summary>
    public IReadOnlyList<string> Paths(object? state)
    {
        if (state is string text && text.TrimStart().StartsWith('['))
        {
            try { return JsonSerializer.Deserialize<List<string>>(text)?.Where(p => !string.IsNullOrWhiteSpace(p)).ToArray() ?? []; }
            catch (JsonException) { return []; }
        }
        return Items(state).Select(PropertyPath.Format).Where(p => p.Length > 0).ToArray();
    }
    /// <summary>Whether a value is already a URL (absolute http(s), root-relative or a data image), not a stored path.</summary>
    public static bool IsUrl(string path) => path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith('/') || path.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase);
    static string Length(string value) => System.Text.RegularExpressions.Regex.IsMatch(value, @"^\d+(\.\d+)?(px|rem|em|%)?$") ? (char.IsDigit(value[^1]) ? value + "px" : value) : throw new ArgumentException("Use a CSS length such as 8rem or 40px.", nameof(value));
}

/// <summary>A color swatch for a CSS color value (hex, rgb(), hsl() or oklch()).</summary>
public sealed class ColorEntry : Entry<ColorEntry>
{
    ColorEntry(string name) : base(name) { }
    static readonly System.Text.RegularExpressions.Regex CssColor = new(@"^(#[0-9a-fA-F]{3,8}|(rgb|rgba|hsl|hsla|oklch|oklab)\([0-9.,%\s/a-z-]+\))$");
    public bool IsCopyable { get; private set; }
    public string CopyMessageText { get; private set; } = "Copied!";
    public static ColorEntry Make(string name) => new(name);
    public ColorEntry Copyable(bool copyable = true, string? message = null) { IsCopyable = copyable; if (message is not null) CopyMessageText = message; return this; }
    /// <summary>The value when it is a safe CSS color, otherwise null.</summary>
    public static string? SafeColor(object? state) => state is string text && CssColor.IsMatch(text.Trim()) ? text.Trim() : null;
}

/// <summary>Code in a monospace block with a language label and an optional copy button. Objects are shown as indented JSON.</summary>
public sealed class CodeEntry : Entry<CodeEntry>
{
    CodeEntry(string name) : base(name) { }
    public string? LanguageName { get; private set; }
    public bool IsCopyable { get; private set; }
    public string CopyMessageText { get; private set; } = "Copied!";
    public string? MaxHeightValue { get; private set; }
    public static CodeEntry Make(string name) => new(name);
    /// <summary>The language shown above the code (json, php, csharp, html, sql ...). JSON is pretty-printed.</summary>
    public CodeEntry Language(string language) { LanguageName = language; return this; }
    /// <summary>Filament's grammar(): an alias of Language.</summary>
    public CodeEntry Grammar(string language) => Language(language);
    public CodeEntry Copyable(bool copyable = true, string? message = null) { IsCopyable = copyable; if (message is not null) CopyMessageText = message; return this; }
    public CodeEntry MaxHeight(string height) { MaxHeightValue = System.Text.RegularExpressions.Regex.IsMatch(height, @"^\d+(px|rem)$") ? height : throw new ArgumentException("Use px or rem.", nameof(height)); return this; }
    public string Code(object? state)
    {
        if (Formatter is not null) return Formatter(state);
        if (state is null) return "";
        if (state is string text)
        {
            if (LanguageName is "json" && text.Length > 0)
            {
                try { using var document = JsonDocument.Parse(text); return JsonSerializer.Serialize(document.RootElement, Indented); }
                catch (JsonException) { }
            }
            return text;
        }
        return JsonSerializer.Serialize(state, Indented);
    }
    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
}

/// <summary>A two-column table of a dictionary or a JSON object.</summary>
public sealed class KeyValueEntry : Entry<KeyValueEntry>
{
    KeyValueEntry(string name) : base(name) { }
    public string KeyLabelText { get; private set; } = "Key";
    public string ValueLabelText { get; private set; } = "Value";
    public static KeyValueEntry Make(string name) => new(name);
    public KeyValueEntry KeyLabel(string label) { KeyLabelText = label; return this; }
    public KeyValueEntry ValueLabel(string label) { ValueLabelText = label; return this; }
    public IReadOnlyList<KeyValuePair<string, string>> Pairs(object? state)
    {
        switch (state)
        {
            case null: return [];
            case string text when text.Length > 0:
                try
                {
                    using var document = JsonDocument.Parse(text);
                    if (document.RootElement.ValueKind != JsonValueKind.Object) return [];
                    return document.RootElement.EnumerateObject().Select(p => new KeyValuePair<string, string>(p.Name,
                        p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()! : p.Value.ValueKind == JsonValueKind.Null ? "" : p.Value.GetRawText())).ToArray();
                }
                catch (JsonException) { return []; }
            case System.Collections.IDictionary dictionary:
                return dictionary.Keys.Cast<object>().Select(k => new KeyValuePair<string, string>(PropertyPath.Format(k), PropertyPath.Format(dictionary[k]))).ToArray();
            case System.Collections.IEnumerable list and not string:
                return list.Cast<object?>().Select(item => item switch
                {
                    KeyValuePair<string, string> p => p,
                    KeyValuePair<string, object?> p => new KeyValuePair<string, string>(p.Key, PropertyPath.Format(p.Value)),
                    _ => new KeyValuePair<string, string>("", PropertyPath.Format(item))
                }).ToArray();
            default: return [];
        }
    }
}

/// <summary>
/// Repeats child entries for every item of a collection (a list property, or a JSON array of objects):
/// <c>RepeatableEntry.Make("Comments").Schema(TextEntry.Make("Author"), TextEntry.Make("Body"))</c>.
/// Child entry names are read from each item.
/// </summary>
public sealed class RepeatableEntry : Entry<RepeatableEntry>
{
    RepeatableEntry(string name) : base(name) { }
    public IReadOnlyList<Component> ItemSchema { get; private set; } = [];
    public int ColumnCount { get; private set; } = 1;
    public int GridColumnCount { get; private set; } = 1;
    public bool IsTable { get; private set; }
    public bool IsContained { get; private set; } = true;
    public static RepeatableEntry Make(string name) => new(name);
    /// <summary>The entries shown for each item. They are not part of the record's own entries.</summary>
    public RepeatableEntry Schema(params Component[] components) { ItemSchema = components.ToArray(); return this; }
    /// <summary>Columns of each item's grid.</summary>
    public RepeatableEntry Columns(int columns) { ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1); ColumnCount = columns; return this; }
    /// <summary>Items side by side in a grid of this many columns.</summary>
    public RepeatableEntry Grid(int columns) { ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1); GridColumnCount = columns; return this; }
    /// <summary>Items as table rows, one column per child entry.</summary>
    public RepeatableEntry Table(bool table = true) { IsTable = table; return this; }
    public RepeatableEntry Contained(bool contained = true) { IsContained = contained; return this; }
    /// <summary>The items: objects of a list, or dictionaries for a JSON array of objects.</summary>
    public IReadOnlyList<object> ItemsOf(object? state)
    {
        if (state is string text)
        {
            if (text.Length == 0) return [];
            try
            {
                using var document = JsonDocument.Parse(text);
                if (document.RootElement.ValueKind != JsonValueKind.Array) return [];
                return document.RootElement.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object)
                    .Select(e => (object)new JsonItem(e.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.ValueKind switch
                    {
                        JsonValueKind.String => (object?)p.Value.GetString(), JsonValueKind.Number => p.Value.GetDecimal(),
                        JsonValueKind.True => true, JsonValueKind.False => false, JsonValueKind.Null => null, _ => p.Value.GetRawText()
                    }))).ToArray();
            }
            catch (JsonException) { return []; }
        }
        return Items(state).Where(i => i is not null).Cast<object>().ToArray();
    }
}

/// <summary>An item of a JSON array: entries read its keys by name (State reads it through the indexer).</summary>
public sealed class JsonItem(Dictionary<string, object?> values)
{
    public IReadOnlyDictionary<string, object?> Values => values;
    public object? this[string key] => values.GetValueOrDefault(key);
}
