namespace DotBlaze.Panel.Navigation;

/// <summary>
/// A custom sidebar link, like Filament's NavigationItem:
/// <c>NavigationItem.Make("Docs").Url("https://…", openInNewTab: true).Icon("heroicon-o-book-open").Group("Help").Sort(3)</c>.
/// Register it with <c>Panel.NavigationItems(...)</c>. Resources and pages build their items from their navigation properties.
/// </summary>
public sealed class NavigationItem
{
    public string LabelText { get; private set; } = "";
    public string? UrlValue { get; private set; }
    public bool OpensUrlInNewTab { get; private set; }
    public string? IconName { get; private set; }
    public string? ActiveIconName { get; private set; }
    public string? GroupName { get; private set; }
    public int SortValue { get; private set; }
    public string? BadgeText { get; private set; }
    public string? BadgeColorName { get; private set; }
    public string? BadgeTooltipText { get; private set; }
    public Func<bool>? VisibleWhen { get; private set; }
    public Func<bool>? ActiveWhen { get; private set; }
    /// <summary>Set while the navigation is built: true for the current page.</summary>
    public bool IsActive { get; internal set; }

    public static NavigationItem Make(string label) => new() { LabelText = label };
    public NavigationItem Label(string label) { LabelText = label; return this; }
    /// <summary>A relative or http(s) URL.</summary>
    public NavigationItem Url(string url, bool openInNewTab = false)
    {
        if (!Notifications.NotificationAction.IsSafeUrl(url)) throw new ArgumentException("Use a relative or http(s) URL.", nameof(url));
        UrlValue = url; OpensUrlInNewTab = openInNewTab; return this;
    }
    public NavigationItem OpenUrlInNewTab(bool value = true) { OpensUrlInNewTab = value; return this; }
    public NavigationItem Icon(string? icon) { IconName = icon; return this; }
    /// <summary>The icon of the active item; defaults to the solid variant of a Heroicons outline icon.</summary>
    public NavigationItem ActiveIcon(string? icon) { ActiveIconName = icon; return this; }
    public NavigationItem Group(string? group) { GroupName = group; return this; }
    public NavigationItem Sort(int sort) { SortValue = sort; return this; }
    /// <summary>A count or short text after the label, in a panel color (default primary).</summary>
    public NavigationItem Badge(string? badge, string? color = null)
    {
        if (color is not null && !System.Text.RegularExpressions.Regex.IsMatch(color, "^[a-z][a-z0-9-]*$")) throw new ArgumentException("Use a panel color name.", nameof(color));
        BadgeText = badge; BadgeColorName = color; return this;
    }
    public NavigationItem BadgeTooltip(string? tooltip) { BadgeTooltipText = tooltip; return this; }
    public NavigationItem Visible(bool visible = true) { VisibleWhen = () => visible; return this; }
    public NavigationItem Visible(Func<bool> visible) { VisibleWhen = visible; return this; }
    public NavigationItem Hidden(bool hidden = true) => Visible(!hidden);
    /// <summary>When the item counts as the current page (by default: its URL is the request path).</summary>
    public NavigationItem IsActiveWhen(Func<bool> active) { ActiveWhen = active; return this; }

    internal NavigationItem Copy() => (NavigationItem)MemberwiseClone();

    /// <summary>The icon to draw: the active icon on the current page (or the solid Heroicons variant of the icon).</summary>
    public string? CurrentIcon => !IsActive ? IconName : ActiveIconName ?? IconName switch
    {
        { } name when name.StartsWith("heroicon-o-", StringComparison.Ordinal) => "heroicon-s-" + name[11..],
        { } name when name.StartsWith("o-", StringComparison.Ordinal) => "s-" + name[2..],
        var name => name,
    };
}

/// <summary>
/// A sidebar group: <c>NavigationGroup.Make("Content").Icon("heroicon-o-newspaper").Collapsed()</c>. Groups are listed in
/// the order they are registered with <c>Panel.NavigationGroups(...)</c>; others follow in the order items name them.
/// </summary>
public sealed class NavigationGroup
{
    public string LabelText { get; private set; } = "";
    public string? IconName { get; private set; }
    public bool IsCollapsible { get; private set; } = true;
    public bool IsCollapsed { get; private set; }
    public IReadOnlyList<NavigationItem> Items { get; internal set; } = [];

    public static NavigationGroup Make(string label) => new() { LabelText = label };
    public NavigationGroup Label(string label) { LabelText = label; return this; }
    /// <summary>An icon before the label. Filament omits item icons in groups with an icon; so does the panel.</summary>
    public NavigationGroup Icon(string? icon) { IconName = icon; return this; }
    public NavigationGroup Collapsible(bool collapsible = true) { IsCollapsible = collapsible; return this; }
    /// <summary>Starts collapsed (the user's choice is then remembered in the browser).</summary>
    public NavigationGroup Collapsed(bool collapsed = true) { IsCollapsed = collapsed; IsCollapsible |= collapsed; return this; }

    internal NavigationGroup With(IReadOnlyList<NavigationItem> items) { var copy = (NavigationGroup)MemberwiseClone(); copy.Items = items; return copy; }
    /// <summary>The CSS-safe key used to remember the collapsed state.</summary>
    public string Key => System.Text.RegularExpressions.Regex.Replace(LabelText.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
}

/// <summary>
/// An item of the user menu: <c>MenuItem.Make().Label("Settings").Icon("heroicon-o-cog-6-tooth").Url("/settings")</c>.
/// Register with <c>Panel.UserMenuItems(...)</c>; the keys "profile" and "logout" customize the built-in items.
/// </summary>
public sealed class MenuItem
{
    public string? LabelText { get; private set; }
    public string? IconName { get; private set; }
    public string? UrlValue { get; private set; }
    public bool OpensUrlInNewTab { get; private set; }
    public string? ColorName { get; private set; }
    public int SortValue { get; private set; }
    public Func<bool>? VisibleWhen { get; private set; }
    /// <summary>"link" for a URL, or "post" for a form posted to the URL (with the CSRF token), as the logout item is.</summary>
    public string Method { get; private set; } = "link";

    public static MenuItem Make() => new();
    public MenuItem Label(string label) { LabelText = label; return this; }
    public MenuItem Icon(string? icon) { IconName = icon; return this; }
    public MenuItem Url(string url, bool openInNewTab = false)
    {
        if (!Notifications.NotificationAction.IsSafeUrl(url)) throw new ArgumentException("Use a relative or http(s) URL.", nameof(url));
        UrlValue = url; OpensUrlInNewTab = openInNewTab; return this;
    }
    public MenuItem Color(string color)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(color, "^[a-z][a-z0-9-]*$")) throw new ArgumentException("Use a panel color name.", nameof(color));
        ColorName = color; return this;
    }
    public MenuItem Sort(int sort) { SortValue = sort; return this; }
    public MenuItem Visible(bool visible = true) { VisibleWhen = () => visible; return this; }
    public MenuItem Visible(Func<bool> visible) { VisibleWhen = visible; return this; }
    public MenuItem Hidden(bool hidden = true) => Visible(!hidden);
    /// <summary>Posts a form to the URL instead of following a link.</summary>
    public MenuItem PostAction(bool post = true) { Method = post ? "post" : "link"; return this; }
    public bool IsVisible => VisibleWhen?.Invoke() ?? true;
    internal MenuItem Copy() => (MenuItem)MemberwiseClone();
}
