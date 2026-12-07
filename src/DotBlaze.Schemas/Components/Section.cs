namespace DotBlaze.Schemas.Components;

/// <summary>Checks for option values that end up in class names and attributes.</summary>
public static class SchemaGuard
{
    static readonly System.Text.RegularExpressions.Regex Identifier = new("^[a-z][a-z0-9-]*$");
    /// <summary>A palette name such as primary, gray, success, danger, warning, info or any color registered with Panel.Colors(...).</summary>
    public static string Color(string color) => Identifier.IsMatch(color) ? color : throw new ArgumentException("Colors are lowercase palette names such as primary or success.", nameof(color));
    public static string OneOf(string value, string name, params string[] allowed) =>
        allowed.Contains(value) ? value : throw new ArgumentException($"{name} must be one of: {string.Join(", ", allowed)}.", name);
    public static readonly string[] Sizes = ["xs", "sm", "md", "lg"];
    public static readonly string[] Weights = ["thin", "light", "normal", "medium", "semibold", "bold", "extrabold", "black"];
    public static readonly string[] FontFamilies = ["sans", "serif", "mono"];
}

/// <summary>
/// A card with a heading, an optional description and icon, that groups components in a grid.
/// It can be collapsible, compact, "aside" (heading on the left), and has a header slot for actions or badges.
/// </summary>
public class Section : LayoutComponent<Section>
{
    public string? DescriptionText { get; private set; }
    public string? IconName { get; private set; }
    public string? IconColorName { get; private set; }
    public bool IsAside { get; private set; }
    public bool IsCollapsible { get; private set; }
    public bool IsCollapsed { get; private set; }
    public bool IsCompact { get; private set; }
    public bool IsSecondary { get; private set; }
    public bool IsContained { get; private set; } = true;
    public IReadOnlyList<Component> HeaderComponents { get; private set; } = [];
    public IReadOnlyList<Component> FooterComponents { get; private set; } = [];
    public Section() { }
    public static Section Make(string? heading = null) => new() { LabelText = heading ?? "" };
    public Section Heading(string heading) { LabelText = heading; return this; }
    public Section Description(string text) { DescriptionText = text; return this; }
    /// <summary>A heroicon shown before the heading, e.g. "heroicon-o-user".</summary>
    public Section Icon(string icon, string? color = null) { IconName = icon; IconColorName = color is null ? null : SchemaGuard.Color(color); return this; }
    public Section IconColor(string color) { IconColorName = SchemaGuard.Color(color); return this; }
    /// <summary>Puts the heading and description in a column on the left of the card (Filament's aside()).</summary>
    public Section Aside(bool aside = true) { IsAside = aside; return this; }
    public Section Collapsible(bool collapsible = true) { IsCollapsible = collapsible; return this; }
    /// <summary>Starts collapsed (implies collapsible).</summary>
    public Section Collapsed(bool collapsed = true) { IsCollapsed = collapsed; if (collapsed) IsCollapsible = true; return this; }
    public Section Compact(bool compact = true) { IsCompact = compact; return this; }
    /// <summary>A gray, less prominent card.</summary>
    public Section Secondary(bool secondary = true) { IsSecondary = secondary; return this; }
    /// <summary>Without a card: only the heading and the content (Filament's contained(false)).</summary>
    public Section Contained(bool contained = true) { IsContained = contained; return this; }
    /// <summary>Components rendered in the header, on the right of the heading (actions, badges, links).</summary>
    public Section HeaderActions(params Component[] components) { HeaderComponents = components.ToArray(); return this; }
    /// <summary>Components rendered in a footer below the content.</summary>
    public Section FooterActions(params Component[] components) { FooterComponents = components.ToArray(); return this; }
}

/// <summary>A plain grid of components: <c>Grid.Make(2)</c> or <c>Grid.Make(new { @default = 1, md = 2, xl = 3 })</c>.</summary>
public sealed class Grid : LayoutComponent<Grid>
{
    public static Grid Make(int columns = 2) => new Grid().Columns(columns);
    public static Grid Make(object columns) => new Grid().Columns(columns);
}

/// <summary>
/// Components side by side in a row. Each component grows to share the space unless it calls <c>.Grow(false)</c>.
/// Below the From breakpoint (md by default) the components stack.
/// </summary>
public sealed class Flex : LayoutComponent<Flex>
{
    public string FromBreakpoint { get; private set; } = "md";
    public string Alignment { get; private set; } = "start";
    public static Flex Make(params Component[] components) => new Flex().Schema(components);
    public Flex From(string breakpoint) { FromBreakpoint = SchemaGuard.OneOf(breakpoint, nameof(breakpoint), "default", "sm", "md", "lg", "xl", "2xl"); return this; }
    public Flex VerticalAlignment(string alignment) { Alignment = SchemaGuard.OneOf(alignment, nameof(alignment), "start", "center", "end"); return this; }
    public Flex VerticallyAlignCenter() => VerticalAlignment("center");
    public Flex VerticallyAlignEnd() => VerticalAlignment("end");
}

/// <summary>A bordered group with a legend. Two columns by default, like Filament.</summary>
public sealed class Fieldset : LayoutComponent<Fieldset>
{
    public bool IsContained { get; private set; } = true;
    public Fieldset() { GridColumns = new(1, Lg: 2); }
    public static Fieldset Make(string label) => new() { LabelText = label };
    public Fieldset Label(string label) { LabelText = label; return this; }
    /// <summary>Without the border and padding.</summary>
    public Fieldset Contained(bool contained = true) { IsContained = contained; return this; }
}
