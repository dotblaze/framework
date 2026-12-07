using DotBlaze.Icon;
using Microsoft.AspNetCore.Html;

namespace DotBlaze.Panel;

/// <summary>
/// Renders icons by Filament-style name ("heroicon-o-users", "heroicon-m-plus", "lucide-house") from DotBlaze.Icon.
/// Short names ("o-eye", "m-plus") mean Heroicons, and names registered with Panel.Icons() act as aliases.
/// </summary>
public static class PanelIcons
{
    static readonly IconRenderer Renderer = new();

    /// <summary>The full icon name after aliases and the short Heroicons form are resolved.</summary>
    public static string Resolve(string name)
    {
        if (PanelContext.CurrentOrNull?.Panel?.IconAliases.TryGetValue(name, out var alias) == true) name = alias;
        else if (PanelIconAlias.Defaults.TryGetValue(name, out var fallback)) name = fallback;
        return name.Length > 2 && name[1] == '-' && name[0] is 'o' or 'm' or 's' or 'c' ? "heroicon-" + name : name;
    }

    /// <summary>Renders the icon as a decorative inline SVG with the given classes.</summary>
    public static IHtmlContent Svg(string name, string @class = "fi-icon") =>
        Renderer.Render(Resolve(name), new ComponentAttributes([new("class", @class)]))
            ?? throw new ArgumentException($"Unknown icon '{name}'. Use a DotBlaze.Icon name such as heroicon-o-users.", nameof(name));

    /// <summary>Renders the icon, or nothing when name is null or empty.</summary>
    public static IHtmlContent Optional(string? name, string @class = "fi-icon") => string.IsNullOrEmpty(name) ? HtmlString.Empty : Svg(name, @class);
}
