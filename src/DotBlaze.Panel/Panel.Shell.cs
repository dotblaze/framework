using System.Reflection;
using DotBlaze.Panel.Navigation;
using DotBlaze.Support.Colors;

namespace DotBlaze.Panel;

public partial class PanelOptions
{
    internal List<Type> PageTypes { get; } = [];
    /// <summary>Custom page routes by route key ("page-{slug}"), filled at boot.</summary>
    internal Dictionary<string, Type> PageRoutes { get; } = new(StringComparer.Ordinal);
    internal List<NavigationGroup> NavigationGroupList { get; } = [];
    internal List<NavigationItem> NavigationItemList { get; } = [];
    internal Dictionary<string, MenuItem> UserMenuItemList { get; } = new(StringComparer.Ordinal);
    public bool HasNavigation { get; internal set; } = true;
    public bool IsSidebarCollapsibleOnDesktop { get; internal set; }
    public bool IsSidebarFullyCollapsibleOnDesktop { get; internal set; }
    public bool HasTopNavigation { get; internal set; }
    public bool HasBreadcrumbs { get; internal set; } = true;
    public bool HasCollapsibleNavigationGroups { get; internal set; } = true;
    public string? SidebarWidthValue { get; internal set; }
    public string? CollapsedSidebarWidthValue { get; internal set; }
    public string? BrandLogoUrl { get; internal set; }
    public string? DarkModeBrandLogoUrl { get; internal set; }
    public string BrandLogoHeightValue { get; internal set; } = "1.5rem";
    public string? FaviconUrl { get; internal set; }
    /// <summary>The maximum width of the page content (Filament's maxContentWidth): sm … 7xl, full or screen-2xl.</summary>
    public string MaxContentWidthValue { get; internal set; } = "7xl";
    /// <summary>The theme used before the user picks one: light, dark or system.</summary>
    public string DefaultThemeModeValue { get; internal set; } = "system";
    public bool HasDatabaseNotifications { get; internal set; }
    public string? DatabaseNotificationsPollingInterval { get; internal set; } = "30s";
    public bool HasBroadcastNotifications { get; internal set; }
    /// <summary>The URL of SignalR's browser client (signalr.js), loaded before the broadcasting client.</summary>
    public string? SignalRScriptUrl { get; internal set; }
    public string? ProfileUrl { get; internal set; }
    public string? LogoutUrlValue { get; internal set; }
    public bool HasLogout { get; internal set; } = true;
    public bool IsSpa { get; internal set; }
    public bool UsesEsm { get; internal set; }
    /// <summary>Uses the user's avatar URL (null for initials).</summary>
    public Func<object, string?>? AvatarUrlResolver { get; internal set; }

    internal static readonly string[] ContentWidths = ["xs", "sm", "md", "lg", "xl", "2xl", "3xl", "4xl", "5xl", "6xl", "7xl", "full", "screen-sm", "screen-md", "screen-lg", "screen-xl", "screen-2xl", "screen"];
}

public sealed partial class Panel
{
    /// <summary>Loads the ES module build of the Panel runtime.</summary>
    public Panel UseEsm(bool enabled = true) { UsesEsm = enabled; return this; }

    /// <summary>Registers color palettes from an object: <c>.Colors(new { primary = Color.Indigo, danger = Color.Rose })</c>.</summary>
    public Panel Colors(object colors)
    {
        if (colors is IReadOnlyDictionary<string, Palette> map) return Colors(map);
        var palettes = new Dictionary<string, Palette>(StringComparer.Ordinal);
        foreach (var property in colors.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            palettes[property.Name] = property.GetValue(colors) switch
            {
                Palette palette => palette,
                string css => Color.From(css),
                _ => throw new ArgumentException($"Color '{property.Name}' must be a Palette (Color.Indigo) or a CSS color.", nameof(colors)),
            };
        return Colors(palettes);
    }

    // ---- Pages ----
    /// <summary>Registers custom pages (subclasses of <see cref="global::DotBlaze.Panel.Pages.Page"/>). A <see cref="global::DotBlaze.Panel.Pages.Dashboard"/> subclass replaces the dashboard.</summary>
    public Panel Pages(params Type[] pages)
    {
        foreach (var page in pages)
            if (page.IsAbstract || !typeof(global::DotBlaze.Panel.Pages.Page).IsAssignableFrom(page)) throw new ArgumentException($"{page.Name} is not a concrete panel page.", nameof(pages));
        PageTypes.AddRange(pages); return this;
    }
    public Panel DiscoverPages(Assembly assembly, string @namespace)
    {
        PageTypes.AddRange(assembly.GetTypes().Where(t => !t.IsAbstract && !t.ContainsGenericParameters && typeof(global::DotBlaze.Panel.Pages.Page).IsAssignableFrom(t)
            && (t.Namespace == @namespace || t.Namespace?.StartsWith(@namespace + ".", StringComparison.Ordinal) == true)));
        return this;
    }
    /// <summary>Discovers widgets (subclasses of Widget) in a namespace; the dashboard shows them by Sort.</summary>
    public Panel DiscoverWidgets(Assembly assembly, string @namespace)
    {
        WidgetTypes.AddRange(assembly.GetTypes().Where(t => !t.IsAbstract && !t.ContainsGenericParameters && typeof(global::DotBlaze.Widgets.Widget).IsAssignableFrom(t)
            && (t.Namespace == @namespace || t.Namespace?.StartsWith(@namespace + ".", StringComparison.Ordinal) == true)));
        return this;
    }

    // ---- Navigation ----
    /// <summary>Declares navigation groups in order: <c>.NavigationGroups(NavigationGroup.Make("Content").Icon(...), "Settings")</c>.</summary>
    public Panel NavigationGroups(params object[] groups)
    {
        foreach (var group in groups)
            NavigationGroupList.Add(group switch
            {
                NavigationGroup g => g,
                string label => NavigationGroup.Make(label),
                _ => throw new ArgumentException("Use NavigationGroup.Make(...) or a label.", nameof(groups)),
            });
        return this;
    }
    /// <summary>Adds custom sidebar links.</summary>
    public Panel NavigationItems(params NavigationItem[] items) { NavigationItemList.AddRange(items); return this; }
    /// <summary>Hides the sidebar navigation (and the sidebar) entirely.</summary>
    public Panel Navigation(bool enabled) { HasNavigation = enabled; return this; }
    /// <summary>On desktop, a button collapses the sidebar to icons (Filament's sidebarCollapsibleOnDesktop).</summary>
    public Panel SidebarCollapsibleOnDesktop(bool value = true) { IsSidebarCollapsibleOnDesktop = value; return this; }
    /// <summary>On desktop, a button hides the sidebar completely.</summary>
    public Panel SidebarFullyCollapsibleOnDesktop(bool value = true) { IsSidebarFullyCollapsibleOnDesktop = value; return this; }
    public Panel SidebarWidth(string width) { SidebarWidthValue = CssLength(width); return this; }
    public Panel CollapsedSidebarWidth(string width) { CollapsedSidebarWidthValue = CssLength(width); return this; }
    /// <summary>Shows the navigation in the topbar instead of a sidebar on desktop.</summary>
    public Panel TopNavigation(bool value = true) { HasTopNavigation = value; return this; }
    public Panel Breadcrumbs(bool value = true) { HasBreadcrumbs = value; return this; }
    public Panel CollapsibleNavigationGroups(bool value = true) { HasCollapsibleNavigationGroups = value; return this; }

    // ---- User menu ----
    /// <summary>Adds user menu items; the keys "profile" and "logout" change the built-in items (label, icon, URL, visibility).</summary>
    public Panel UserMenuItems(IReadOnlyDictionary<string, MenuItem> items)
    {
        foreach (var (key, item) in items)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(key, "^[a-z][a-z0-9-]*$")) throw new ArgumentException("Use lowercase keys.", nameof(items));
            UserMenuItemList[key] = item;
        }
        return this;
    }
    public Panel UserMenuItems(params MenuItem[] items)
    {
        foreach (var item in items) UserMenuItemList["item-" + UserMenuItemList.Count] = item;
        return this;
    }
    /// <summary>Adds a "Profile" link to the user menu.</summary>
    public Panel Profile(string url)
    {
        if (!Notifications.NotificationAction.IsSafeUrl(url)) throw new ArgumentException("Use a relative or http(s) URL.", nameof(url));
        ProfileUrl = url; return this;
    }
    /// <summary>The URL the "Sign out" item posts to. By default the app's route named "logout", when it exists.</summary>
    public Panel LogoutUrl(string url)
    {
        if (!Notifications.NotificationAction.IsSafeUrl(url)) throw new ArgumentException("Use a relative or http(s) URL.", nameof(url));
        LogoutUrlValue = url; return this;
    }
    public Panel Logout(bool enabled) { HasLogout = enabled; return this; }
    /// <summary>Resolves the avatar image URL of a user (initials are shown when it returns null). Users can also implement IHasAvatar.</summary>
    public Panel UserAvatarUsing(Func<object, string?> resolver) { AvatarUrlResolver = resolver; return this; }

    // ---- Notifications ----
    /// <summary>Shows the bell in the topbar with the user's database notifications in a slide-over.</summary>
    public Panel DatabaseNotifications(bool enabled = true) { HasDatabaseNotifications = enabled; return this; }
    /// <summary>How often the bell refreshes ("30s" by default); null turns polling off.</summary>
    public Panel DatabaseNotificationsPolling(string? interval)
    {
        if (interval is not null && !global::DotBlaze.Widgets.Widget.IsValidInterval(interval)) throw new ArgumentException("Use an interval such as 30s or 500ms.", nameof(interval));
        DatabaseNotificationsPollingInterval = interval; return this;
    }
    /// <summary>
    /// Shows broadcast notifications at once as toasts (and refreshes the bell) through the app's broadcasting
    /// (SignalR at /broadcasting). signalRScript is the URL of SignalR's browser client, such as "/build/signalr.js".
    /// </summary>
    public Panel BroadcastNotifications(bool enabled = true, string? signalRScript = "/build/signalr.js")
    {
        if (signalRScript is not null && !Notifications.NotificationAction.IsSafeUrl(signalRScript)) throw new ArgumentException("Use a relative or http(s) URL.", nameof(signalRScript));
        HasBroadcastNotifications = enabled; SignalRScriptUrl = signalRScript; return this;
    }

    // ---- Appearance ----
    /// <summary>An image shown instead of the brand name (with the name as its alt text).</summary>
    public Panel BrandLogo(string url) { BrandLogoUrl = SafeAsset(url); return this; }
    public Panel DarkModeBrandLogo(string url) { DarkModeBrandLogoUrl = SafeAsset(url); return this; }
    public Panel BrandLogoHeight(string height) { BrandLogoHeightValue = CssLength(height); return this; }
    public Panel Favicon(string url) { FaviconUrl = SafeAsset(url); return this; }
    /// <summary>The maximum width of page content: xs … 7xl (default), full, screen-sm … screen-2xl or screen.</summary>
    public Panel MaxContentWidth(string width)
    {
        if (!ContentWidths.Contains(width)) throw new ArgumentException($"Use one of {string.Join(", ", ContentWidths)}.", nameof(width));
        MaxContentWidthValue = width; return this;
    }
    /// <summary>The theme used before the user picks one: "light", "dark" or "system" (default).</summary>
    public Panel DefaultThemeMode(string mode)
    {
        if (mode is not ("light" or "dark" or "system")) throw new ArgumentException("Use light, dark or system.", nameof(mode));
        DefaultThemeModeValue = mode; return this;
    }
    /// <summary>Navigates between panel pages without full reloads (live:navigate on panel links).</summary>
    public Panel Spa(bool enabled = true) { IsSpa = enabled; return this; }

    static string CssLength(string value) =>
        System.Text.RegularExpressions.Regex.IsMatch(value, @"^\d+(\.\d+)?(px|rem|em|vw|%)$") ? value : throw new ArgumentException("Use a CSS length such as 20rem.", nameof(value));
    static string SafeAsset(string url) =>
        Notifications.NotificationAction.IsSafeUrl(url) || url.StartsWith("data:image/", StringComparison.Ordinal) && !url.Contains('"') ? url : throw new ArgumentException("Use a relative or http(s) URL.", nameof(url));
}
