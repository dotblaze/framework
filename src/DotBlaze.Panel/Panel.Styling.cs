using DotBlaze.Support.Colors;
using Microsoft.AspNetCore.Html;

namespace DotBlaze.Panel;

/// <summary>Built-in panel styles, independent of the light/dark appearance mode.</summary>
public enum PanelTheme { Default, Noir, Sharp, Soft }

public partial class PanelOptions
{
    public PanelTheme ThemeValue { get; internal set; } = PanelTheme.Default;
    public string ThemeName => ThemeValue.ToString().ToLowerInvariant();
    /// <summary>The panel's named color palettes. primary, danger, gray, info, success and warning always exist.</summary>
    public Dictionary<string, Palette> ColorPalettes { get; } = new(StringComparer.Ordinal)
    {
        ["primary"] = Color.Amber, ["danger"] = Color.Red, ["gray"] = Color.Zinc,
        ["info"] = Color.Blue, ["success"] = Color.Green, ["warning"] = Color.Amber,
    };
    /// <summary>Icon aliases, such as "panels::sidebar.group.collapse-button" → "heroicon-m-chevron-up".</summary>
    public Dictionary<string, string> IconAliases { get; } = new(StringComparer.Ordinal);
    /// <summary>Extra stylesheets (theme files) linked after the panel's own CSS.</summary>
    public List<string> ThemeStylesheets { get; } = [];
    /// <summary>Content rendered at named places in the layout (render hooks such as "panels::body.end").</summary>
    public Dictionary<string, List<Func<IHtmlContent>>> RenderHooks { get; } = new(StringComparer.Ordinal);
    public bool HasDarkMode { get; internal set; } = true;
    public string? FontFamily { get; internal set; }

    public IHtmlContent RenderHook(string name)
    {
        if (!RenderHooks.TryGetValue(name, out var hooks)) return HtmlString.Empty;
        var builder = new HtmlContentBuilder();
        foreach (var hook in hooks) builder.AppendHtml(hook());
        return builder;
    }

    /// <summary>The :root CSS variables (--primary-500 …) and .fi-color-* classes for every palette.</summary>
    public string ColorCss()
    {
        var css = new System.Text.StringBuilder(":root{");
        foreach (var (name, palette) in ColorPalettes)
            foreach (var (shade, value) in palette.Values) css.Append("--").Append(name).Append('-').Append(shade).Append(':').Append(value).Append(';');
        if (FontFamily is not null) css.Append("--fi-font-family:").Append(FontFamily).Append(';');
        css.Append('}');
        foreach (var name in ColorPalettes.Keys)
        {
            css.Append(".fi-color-").Append(name).Append('{');
            foreach (var shade in Palette.Shades) css.Append("--color-").Append(shade).Append(":var(--").Append(name).Append('-').Append(shade).Append(");");
            css.Append('}');
        }
        return css.ToString();
    }
}

public sealed partial class Panel
{
    /// <summary>Registers or replaces color palettes: .Colors(new() { ["primary"] = Color.Indigo, ["brand"] = Color.From("#0ea5e9") }).</summary>
    public Panel Colors(IReadOnlyDictionary<string, Palette> colors)
    {
        foreach (var (name, palette) in colors)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-z][a-z0-9-]*$")) throw new ArgumentException("Color names must be lowercase identifiers.", nameof(colors));
            ColorPalettes[name] = palette;
        }
        if (colors.TryGetValue("primary", out var primary)) PrimaryColorValue = primary[500];
        return this;
    }
    /// <summary>Overrides icons by alias or replaces built-in icon names: .Icons(new() { ["panels::topbar.user-menu"] = "heroicon-o-user" }).</summary>
    public Panel Icons(IReadOnlyDictionary<string, string> icons) { foreach (var (alias, icon) in icons) IconAliases[alias] = icon; return this; }
    /// <summary>Selects a built-in style without changing colors, fonts or extra stylesheets.</summary>
    public Panel Theme(PanelTheme theme)
    {
        if (!Enum.IsDefined(theme)) throw new ArgumentOutOfRangeException(nameof(theme));
        ThemeValue = theme; return this;
    }
    /// <summary>Links an additional stylesheet (a theme) after the panel CSS. Use an app-relative or absolute URL.</summary>
    public Panel Theme(string stylesheetUrl)
    {
        if (!Uri.TryCreate(stylesheetUrl, UriKind.RelativeOrAbsolute, out var uri) || stylesheetUrl.Contains('"') || stylesheetUrl.Contains('<') || uri.IsAbsoluteUri && uri.Scheme is not ("https" or "http"))
            throw new ArgumentException("Use a relative path or an http(s) URL.", nameof(stylesheetUrl));
        ThemeStylesheets.Add(stylesheetUrl); return this;
    }
    /// <summary>Renders content at a named place in the layout, as Filament render hooks do.</summary>
    public Panel RenderHook(string name, Func<IHtmlContent> content)
    {
        if (!RenderHooks.TryGetValue(name, out var list)) RenderHooks[name] = list = [];
        list.Add(content); return this;
    }
    public Panel DarkMode(bool enabled = true) { HasDarkMode = enabled; return this; }
    /// <summary>Sets the CSS font-family stack, such as "'Poppins', sans-serif" (load the font with a theme or render hook).</summary>
    public Panel Font(string family)
    {
        if (family.IndexOfAny(['<', '>', '{', '}', ';']) >= 0) throw new ArgumentException("Use a plain font-family value.", nameof(family));
        FontFamily = family; return this;
    }
}

/// <summary>Render hook names, matching Filament's.</summary>
public static class PanelsRenderHook
{
    public const string HeadStart = "panels::head.start", HeadEnd = "panels::head.end", BodyStart = "panels::body.start", BodyEnd = "panels::body.end";
    public const string SidebarNavStart = "panels::sidebar.nav.start", SidebarNavEnd = "panels::sidebar.nav.end", SidebarFooter = "panels::sidebar.footer";
    public const string TopbarStart = "panels::topbar.start", TopbarEnd = "panels::topbar.end", UserMenuBefore = "panels::user-menu.before", UserMenuAfter = "panels::user-menu.after";
    public const string ContentStart = "panels::content.start", ContentEnd = "panels::content.end", PageStart = "panels::page.start", PageEnd = "panels::page.end";
    public const string FooterStart = "panels::footer";
    public const string GlobalSearchBefore = "panels::global-search.before", GlobalSearch = "panels::global-search", GlobalSearchAfter = "panels::global-search.after";
    public const string PageHeaderActionsBefore = "panels::page.header.actions.before", PageHeaderActionsAfter = "panels::page.header.actions.after";
    public const string PageHeaderWidgetsBefore = "panels::page.header-widgets.before", PageHeaderWidgetsAfter = "panels::page.header-widgets.after";
    public const string PageFooterWidgetsBefore = "panels::page.footer-widgets.before", PageFooterWidgetsAfter = "panels::page.footer-widgets.after";
    public const string UserMenuProfileBefore = "panels::user-menu.profile.before", UserMenuProfileAfter = "panels::user-menu.profile.after";
    public const string DatabaseNotificationsBefore = "panels::topbar.database-notifications.before";
}
