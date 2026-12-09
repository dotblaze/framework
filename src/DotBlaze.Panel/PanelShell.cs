using DotBlaze.Panel.Navigation;
using DotBlaze.Widgets;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Http;

namespace DotBlaze.Panel;

/// <summary>The signed-in user as the panel shows it.</summary>
public sealed record PanelUser(string Name, string? Email, string Initials, string? AvatarUrl);

/// <summary>The model of the layout's partials (sidebar, topbar, user menu).</summary>
public sealed record ShellView(PanelView Page, IReadOnlyList<NavigationGroup> Groups, PanelUser User, string Root, string Home);

/// <summary>A grid of loaded widgets with its columns.</summary>
public sealed record WidgetGridView(IReadOnlyList<Widget> Widgets, WidgetColumns Columns, string? ExtraClass = null);

/// <summary>Helpers of the panel layout (user menu, badges, widget grids).</summary>
public static class PanelShell
{
    /// <summary>The signed-in user's name, email, initials and avatar.</summary>
    public static PanelUser User(PanelOptions options)
    {
        var user = Auth.User<IAuthenticatable>();
        string? Text(string property) => user?.GetType().GetProperty(property)?.GetValue(user) as string;
        var name = (user as Contracts.IHasName)?.GetPanelName() ?? Text("Name") ?? Text("Email") ?? "Account";
        var initials = string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(part => char.ToUpperInvariant(part[0])));
        var avatar = user is null ? null : options.AvatarUrlResolver?.Invoke(user) ?? (user as Contracts.IHasAvatar)?.GetAvatarUrl();
        if (avatar is not null && !Notifications.NotificationAction.IsSafeUrl(avatar)) avatar = null;
        return new(name, Text("Email"), initials.Length == 0 ? "?" : initials, avatar);
    }

    /// <summary>Resolves the configured sign-out URL, falling back to the panel or application logout route.</summary>
    public static string? LogoutUrl(PanelOptions options)
    {
        if (!options.HasLogout) return null;
        if (options.UserMenuItemList.TryGetValue("logout", out var item) && item.UrlValue is { } custom) return custom;
        if (options.LogoutUrlValue is { } url) return url;
        if (options.HasLogin) return URL.Route("panel." + options.IdValue + ".auth.logout", absolute: false);
        try { return URL.Route("logout", absolute: false); }
        catch (InvalidOperationException) { return null; }
        catch (ArgumentException) { return null; }
    }

    /// <summary>The user menu's custom items (without the built-in profile and logout items), visible and sorted.</summary>
    public static IReadOnlyList<MenuItem> UserMenuItems(PanelOptions options) =>
        options.UserMenuItemList.Where(i => i.Key is not ("profile" or "logout") && i.Value.IsVisible && i.Value.UrlValue is not null).Select(i => i.Value).OrderBy(i => i.SortValue).ToArray();

    /// <summary>The profile item (Panel.Profile() or a "profile" user menu item), or null.</summary>
    public static MenuItem? ProfileItem(PanelOptions options)
    {
        options.UserMenuItemList.TryGetValue("profile", out var custom);
        var url = custom?.UrlValue ?? (options.HasProfile ? URL.Route("panel." + options.IdValue + ".auth.profile", absolute: false) : options.ProfileUrl);
        if (url is null || custom is { IsVisible: false }) return null;
        var item = (custom?.Copy() ?? MenuItem.Make()).Url(url);
        return item.LabelText is null ? item.Label(PanelShell.User(options).Name) : item;
    }

    /// <summary>The logout item's label and icon.</summary>
    public static MenuItem LogoutItem(PanelOptions options)
    {
        options.UserMenuItemList.TryGetValue("logout", out var custom);
        var item = custom?.Copy() ?? MenuItem.Make();
        if (item.LabelText is null) item.Label("Sign out");
        if (item.IconName is null) item.Icon(PanelIconAlias.UserMenuLogoutButton);
        return item;
    }

    /// <summary>A badge (count or short text) in a panel color.</summary>
    public static IHtmlContent Badge(string? text, string? color = null, string? tooltip = null, string extraClass = "")
    {
        if (string.IsNullOrEmpty(text)) return HtmlString.Empty;
        var builder = new HtmlContentBuilder().AppendHtml("<span class=\"fi-badge fi-size-sm fi-color fi-color-").Append(color ?? "primary");
        if (extraClass.Length > 0) builder.AppendHtml(" ").Append(extraClass);
        builder.AppendHtml("\"");
        if (tooltip is not null) builder.AppendHtml(" title=\"").Append(tooltip).AppendHtml("\"");
        return builder.AppendHtml(" aria-hidden=\"true\">").Append(text).AppendHtml("</span>");
    }

    /// <summary>The style of a widget grid (its columns by breakpoint).</summary>
    public static string GridStyle(WidgetColumns columns) => columns.GridStyle();

    /// <summary>The style placing a widget in a grid, with spans capped to the grid's columns at each breakpoint.</summary>
    public static string WidgetStyle(Widget widget, WidgetColumns columns)
    {
        string[] breakpoints = ["default", "sm", "md", "lg", "xl", "2xl"];
        var spans = widget.ResolvedColumnSpans();
        var style = new System.Text.StringBuilder();
        int cols = 1; string? span = null;
        foreach (var breakpoint in breakpoints)
        {
            var changed = false;
            if (columns.Values.TryGetValue(breakpoint, out var c) && c > 0) { cols = c; changed = true; }
            if (spans.TryGetValue(breakpoint, out var s)) { span = s; changed = true; }
            if (!changed || span is null) continue;
            var value = span == "full" ? "1 / -1" : $"span {Math.Min(int.Parse(span), cols)} / span {Math.Min(int.Parse(span), cols)}";
            style.Append("--fi-span-").Append(breakpoint).Append(':').Append(value).Append(';');
        }
        return style.ToString();
    }

    /// <summary>Whether a widget renders through the live widget component (polling, lazy loading or chart filters).</summary>
    public static bool IsLive(Widget widget) =>
        widget is CalendarWidget || Widget.IsValidInterval(widget.PollingInterval) || widget.IsLazy || widget is ChartWidget { } chart && chart.GetFilters() is { Count: > 0 };

    /// <summary>The live:poll attribute name for an interval ("live:poll.10s"), or null.</summary>
    public static string? PollAttribute(string? interval) => Widget.IsValidInterval(interval) ? "live:poll." + interval : null;

    /// <summary>Relative time such as "3 minutes ago" for a UTC timestamp.</summary>
    public static string Ago(DateTime? utc)
    {
        if (utc is not { } value) return "";
        var span = DateTime.UtcNow - DateTime.SpecifyKind(value, DateTimeKind.Utc);
        if (span.TotalSeconds < 45) return "Just now";
        if (span.TotalMinutes < 60) return Plural((int)Math.Max(1, Math.Round(span.TotalMinutes)), "minute");
        if (span.TotalHours < 24) return Plural((int)Math.Round(span.TotalHours), "hour");
        if (span.TotalDays < 30) return Plural((int)Math.Round(span.TotalDays), "day");
        return value.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture);
        static string Plural(int n, string unit) => n + " " + unit + (n == 1 ? "" : "s") + " ago";
    }

    /// <summary>The page's request is on the given panel path (used for "current" links).</summary>
    public static string RequestPath(HttpContext context) => (context.Request.PathBase.Value ?? "") + (context.Request.Path.Value ?? "");
}
