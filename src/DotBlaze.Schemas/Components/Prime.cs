namespace DotBlaze.Schemas.Components;

/// <summary>A colored message box with an icon, a heading and a description (Filament's Callout).</summary>
public sealed class Callout : Component
{
    public string? DescriptionText { get; private set; }
    public string? IconName { get; private set; }
    public string ColorName { get; private set; } = "gray";
    public string? StatusName { get; private set; }
    public IReadOnlyList<Component> FooterComponents { get; private set; } = [];
    public Callout() { ColumnSpanValue = 0; }
    public static Callout Make(string? heading = null) => new() { LabelText = heading ?? "" };
    public Callout Heading(string heading) { LabelText = heading; return this; }
    public Callout Description(string description) { DescriptionText = description; return this; }
    public Callout Icon(string icon) { IconName = icon; return this; }
    public Callout Color(string color) { ColorName = SchemaGuard.Color(color); return this; }
    /// <summary>info, success, warning or danger: sets the color and a matching icon.</summary>
    public Callout Status(string status)
    {
        StatusName = SchemaGuard.OneOf(status, nameof(status), "info", "success", "warning", "danger");
        ColorName = status;
        IconName ??= status switch { "info" => "heroicon-o-information-circle", "success" => "heroicon-o-check-circle", "warning" => "heroicon-o-exclamation-triangle", _ => "heroicon-o-x-circle" };
        return this;
    }
    public Callout Info() => Status("info");
    public Callout Success() => Status("success");
    public Callout Warning() => Status("warning");
    public Callout Danger() => Status("danger");
    /// <summary>Components (actions, links, text) below the description.</summary>
    public Callout Footer(params Component[] components) { FooterComponents = components.ToArray(); return this; }
    public Callout Actions(params Component[] components) => Footer(components);
    public Callout Visible(Func<IReadOnlyDictionary<string, string>, bool> condition) { IsVisible = condition; return this; }
}

/// <summary>A centered placeholder with an icon, a heading, a description and a footer slot for actions.</summary>
public sealed class EmptyState : Component
{
    public string? DescriptionText { get; private set; }
    public string IconName { get; private set; } = "heroicon-o-x-mark";
    public IReadOnlyList<Component> FooterComponents { get; private set; } = [];
    public bool IsContained { get; private set; } = true;
    public EmptyState() { ColumnSpanValue = 0; }
    public static EmptyState Make(string heading) => new() { LabelText = heading };
    public EmptyState Heading(string heading) { LabelText = heading; return this; }
    public EmptyState Description(string description) { DescriptionText = description; return this; }
    public EmptyState Icon(string icon) { IconName = icon; return this; }
    public EmptyState Footer(params Component[] components) { FooterComponents = components.ToArray(); return this; }
    public EmptyState Actions(params Component[] components) => Footer(components);
    public EmptyState Contained(bool contained = true) { IsContained = contained; return this; }
    public EmptyState Visible(Func<IReadOnlyDictionary<string, string>, bool> condition) { IsVisible = condition; return this; }
}

/// <summary>Base of prime components whose content can be fixed or computed from the record and form state.</summary>
public abstract class PrimeComponent<TSelf> : Component where TSelf : PrimeComponent<TSelf>
{
    TSelf Self => (TSelf)this;
    public string? TooltipText { get; private set; }
    public string? AlignmentName { get; private set; }
    public TSelf Tooltip(string tooltip) { TooltipText = tooltip; return Self; }
    /// <summary>start, center or end.</summary>
    public TSelf Alignment(string alignment) { AlignmentName = SchemaGuard.OneOf(alignment, nameof(alignment), "start", "center", "end", "justify"); return Self; }
    public TSelf AlignCenter() => Alignment("center");
    public TSelf AlignEnd() => Alignment("end");
    public TSelf Visible(Func<IReadOnlyDictionary<string, string>, bool> condition) { IsVisible = condition; return Self; }
}

/// <summary>Text, optionally colored, sized, weighted, as a badge or copyable.</summary>
public sealed class Text : PrimeComponent<Text>
{
    Func<SchemaState, string> content = _ => "";
    Func<SchemaState, string?>? colorResolver;
    public string? ColorName { get; private set; }
    public string SizeName { get; private set; } = "sm";
    public string? WeightName { get; private set; }
    public string? FontFamilyName { get; private set; }
    public bool IsBadge { get; private set; }
    public bool IsCopyable { get; private set; }
    public string CopyMessageText { get; private set; } = "Copied!";
    public string? IconName { get; private set; }
    public static Text Make(string content) => new() { content = _ => content };
    /// <summary>Text computed from the record and the form state.</summary>
    public static Text Make(Func<SchemaState, string> content) => new() { content = content };
    public string Content(SchemaState state) => content(state);
    public Text Color(string color) { ColorName = SchemaGuard.Color(color); return this; }
    public Text Color(Func<SchemaState, string?> color) { colorResolver = color; return this; }
    public string? ResolveColor(SchemaState state) => colorResolver?.Invoke(state) is { } c ? SchemaGuard.Color(c) : ColorName;
    /// <summary>xs, sm (default), md or lg.</summary>
    public Text Size(string size) { SizeName = SchemaGuard.OneOf(size, nameof(size), SchemaGuard.Sizes); return this; }
    public Text Weight(string weight) { WeightName = SchemaGuard.OneOf(weight, nameof(weight), SchemaGuard.Weights); return this; }
    public Text FontFamily(string family) { FontFamilyName = SchemaGuard.OneOf(family, nameof(family), SchemaGuard.FontFamilies); return this; }
    public Text Badge(bool badge = true) { IsBadge = badge; return this; }
    public Text Icon(string icon) { IconName = icon; return this; }
    public Text Copyable(bool copyable = true, string? message = null) { IsCopyable = copyable; if (message is not null) CopyMessageText = message; return this; }
}

/// <summary>A single icon.</summary>
public sealed class Icon : PrimeComponent<Icon>
{
    public string IconName { get; private set; } = "";
    public string? ColorName { get; private set; }
    public string SizeName { get; private set; } = "md";
    public static Icon Make(string icon) => new() { IconName = icon };
    public Icon Color(string color) { ColorName = SchemaGuard.Color(color); return this; }
    /// <summary>xs, sm, md (default), lg or xl.</summary>
    public Icon Size(string size) { SizeName = SchemaGuard.OneOf(size, nameof(size), "xs", "sm", "md", "lg", "xl", "2xl"); return this; }
}

/// <summary>An image from a URL.</summary>
public sealed class Image : PrimeComponent<Image>
{
    public string Url { get; private set; } = "";
    public string AltText { get; private set; } = "";
    public string? WidthValue { get; private set; }
    public string? HeightValue { get; private set; }
    public bool IsCircular { get; private set; }
    public static Image Make(string url, string alt) => new() { Url = url, AltText = alt };
    /// <summary>A CSS length, e.g. "12rem" or "200px".</summary>
    public Image ImageWidth(string width) { WidthValue = Length(width); return this; }
    public Image ImageHeight(string height) { HeightValue = Length(height); return this; }
    public Image ImageSize(string size) { WidthValue = HeightValue = Length(size); return this; }
    public Image Circular(bool circular = true) { IsCircular = circular; return this; }
    internal static string Length(string value) => System.Text.RegularExpressions.Regex.IsMatch(value, @"^\d+(\.\d+)?(px|rem|em|%|vw|vh)?$") ? (char.IsDigit(value[^1]) ? value + "px" : value) : throw new ArgumentException("Use a CSS length such as 12rem or 200px.", nameof(value));
}

/// <summary>A bulleted list of components (strings become <see cref="Text"/>).</summary>
public sealed class UnorderedList : PrimeComponent<UnorderedList>
{
    public IReadOnlyList<Component> Items { get; private set; } = [];
    public string SizeName { get; private set; } = "sm";
    public override IReadOnlyList<Component> Children => Items;
    public static UnorderedList Make(params Component[] items) => new() { Items = items.ToArray() };
    public static UnorderedList Make(params string[] items) => new() { Items = items.Select(i => (Component)Text.Make(i)).ToArray() };
    public UnorderedList Size(string size) { SizeName = SchemaGuard.OneOf(size, nameof(size), SchemaGuard.Sizes); return this; }
}

/// <summary>HTML (sanitized before rendering: scripts, event handlers and unsafe URLs are removed) or Markdown.</summary>
public sealed class RichContent : PrimeComponent<RichContent>
{
    Func<SchemaState, string> content = _ => "";
    public bool IsMarkdown { get; private set; }
    public bool IsProse { get; private set; } = true;
    public static RichContent Make(string html) => new() { content = _ => html };
    public static RichContent Make(Func<SchemaState, string> html) => new() { content = html };
    public static RichContent Markdown(string markdown) => new() { content = _ => markdown, IsMarkdown = true };
    public string Content(SchemaState state) => content(state);
    /// <summary>Typography styles for headings, lists and links (on by default).</summary>
    public RichContent Prose(bool prose = true) { IsProse = prose; return this; }
}

/// <summary>
/// Renders your own Razor view (like a Livewire/Blade view in Filament). The view's model is the panel's ComponentView;
/// pass data with <c>ViewData(...)</c> and nest components with <c>Schema(...)</c>.
/// </summary>
public sealed class View : LayoutComponent<View>
{
    public static View Make(string view, IReadOnlyDictionary<string, object?>? data = null)
    {
        var component = new View();
        ComponentExtensions.View(component, view, data);
        return component;
    }
    public View ViewData(IReadOnlyDictionary<string, object?> data) { foreach (var (key, value) in data) ViewDataValues[key] = value; return this; }
}
