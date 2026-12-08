using System.Net;
using System.Text.Json;
using DotBlaze;
using DotBlaze.Panel;
using DotBlaze.Panel.Navigation;
using DotBlaze.Support.Colors;
using DotBlaze.Widgets;
using SampleApp.Models;
using PanelNotification = DotBlaze.Notifications.Notification;

namespace SampleApp.Tests;

/// <summary>The panel shell: layout, navigation, user menu, custom pages, widgets and notifications.</summary>
[Collection("app")]
public class PanelShellTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public void Shell_options_validate_input()
    {
        var panel = DotBlaze.Panel.Panel.Make().Colors(new { primary = Color.Indigo, brand = "#0ea5e9" });
        Assert.Equal(Color.Indigo[500], panel.ColorPalettes["primary"][500]);
        Assert.Contains(".fi-color-brand{", panel.ColorCss());
        Assert.Throws<ArgumentException>(() => DotBlaze.Panel.Panel.Make().Colors(new { primary = 5 }));
        Assert.Throws<ArgumentException>(() => DotBlaze.Panel.Panel.Make().MaxContentWidth("100px"));
        Assert.Throws<ArgumentException>(() => DotBlaze.Panel.Panel.Make().DatabaseNotificationsPolling("5 seconds"));
        Assert.Throws<ArgumentException>(() => DotBlaze.Panel.Panel.Make().BrandLogo("javascript:alert(1)"));
        Assert.Throws<ArgumentException>(() => NavigationItem.Make("Bad").Url("javascript:alert(1)"));
        Assert.Throws<ArgumentException>(() => MenuItem.Make().Url("//evil.example"));
        Assert.Equal("heroicon-s-users", NavigationItem.Make("Users").Icon("heroicon-o-users").Copy2(active: true).CurrentIcon);
        Assert.Equal("Sales Report", new SalesReport().Title);
        Assert.Equal("sales-report", new SalesReport().Slug);
    }

    [Fact]
    public void Widget_spans_are_capped_to_the_grid_columns()
    {
        Assert.Equal("--fi-span-default:span 1 / span 1;--fi-span-md:span 2 / span 2;", PanelShell.WidgetStyle(new WideWidget(), 2));
        Assert.Equal("--fi-span-default:span 1 / span 1;--fi-span-md:span 2 / span 2;", PanelShell.WidgetStyle(new WideWidget(), new WidgetColumns(new Dictionary<string, int> { ["md"] = 2 })) );
        Assert.StartsWith("--fi-span-default:1 / -1;", PanelShell.WidgetStyle(new FullWidget(), 2));
        Assert.Equal("--fi-cols-default:1;--fi-cols-md:2;", ((WidgetColumns)2).GridStyle());
        Assert.Throws<ArgumentException>(() => new BadWidget().ResolvedColumnSpans());
    }

    [Fact]
    public void Notifications_round_trip_and_drop_unsafe_data()
    {
        var notification = PanelNotification.Make().Title("Saved").Body("Body").Success().Duration(3000)
            .Actions(DotBlaze.Notifications.NotificationAction.Make("view").Label("View").Url("/admin/posts").Button());
        var copy = PanelNotification.FromArray(JsonSerializer.SerializeToElement(notification.ToArray()));
        Assert.Equal(("Saved", "Body", "success", 3000), (copy.TitleText, copy.BodyText, copy.StatusName, copy.DurationMilliseconds!.Value));
        Assert.Equal("/admin/posts", copy.ActionList.Single().UrlValue);
        Assert.Equal("heroicon-o-check-circle", copy.ResolvedIcon);
        var forged = PanelNotification.FromArray(JsonDocument.Parse("""{"title":"x","status":"evil","color":"red;}","icon":"<svg>","actions":[{"name":"go","url":"javascript:alert(1)"}]}""").RootElement);
        Assert.Null(forged.StatusName);
        Assert.Null(forged.ColorName);
        Assert.Null(forged.IconName);
        Assert.Null(forged.ActionList.Single().UrlValue);
        Assert.Throws<ArgumentException>(() => DotBlaze.Notifications.NotificationAction.Make("x").Url("javascript:alert(1)"));
    }

    [Fact]
    public async Task Layout_renders_navigation_user_menu_and_dashboard_widgets()
    {
        var browser = await app.SignUp("panel-shell@example.test");
        var home = await browser.GetStringAsync("/admin");
        foreach (var hook in new[] { "fi-body", "fi-layout", "fi-sidebar", "fi-sidebar-nav", "fi-sidebar-item", "fi-topbar", "fi-main", "fi-page", "fi-header-heading", "fi-user-menu", "fi-theme-switcher" })
            Assert.Contains(hook, home);
        Assert.Contains("aria-label=\"Panel navigation\"", home);
        Assert.Contains(">Insights<", home);
        Assert.Contains("href=\"/admin/reports\"", home);
        Assert.Contains("fi-sidebar-group fi-collapsible fi-collapsed", home);   // Help starts collapsed
        Assert.Contains("href=\"/notifications\"", home);
        Assert.Contains("href=\"/settings\"", home);                             // profile and user menu item
        Assert.Contains("action=\"/admin/logout\"", home);
        Assert.Contains("aria-label=\"Enable dark theme\"", home);
        Assert.Contains("Welcome", home);                                         // account widget
        Assert.Contains("Your posts", home);                                      // stats overview
        Assert.Contains("data-fi-chart", home);                                   // chart widget
        Assert.Contains("Latest posts", home);                                    // custom widget view
        Assert.Contains("live:poll.30s", home);                                   // polling widget and bell
        Assert.Contains("fi-topbar-database-notifications", home);
        Assert.Contains("--primary-500:" + Color.Indigo[500], home);
        Assert.Contains("/assets/panel.bundle.js", home);
        Assert.DoesNotContain("/assets/ui.bundle.js", home);
        Assert.Contains("DotBlazeWidgets", await browser.GetStringAsync("/admin/assets/panel.bundle.js"));
        Assert.DoesNotContain("/assets/panel.esm.js", home);
        using var module = await browser.GetAsync("/admin/assets/panel.esm.js");
        Assert.Equal(HttpStatusCode.OK, module.StatusCode);
        Assert.Equal("text/javascript", module.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Custom_pages_render_with_header_widgets_and_badges()
    {
        var browser = await app.SignUp("panel-pages@example.test");
        await browser.Submit("/admin/posts/create", "/admin/posts/create", new() { ["Title"] = "Counted", ["Body"] = "one two three" });
        var page = await browser.GetStringAsync("/admin/reports");
        Assert.Contains("<h1 class=\"fi-header-heading\">Reports</h1>", page);
        Assert.Contains("How your writing is going", page);
        Assert.Contains("You wrote 3 words in 1 posts.", page);
        Assert.Contains("Open posts", page);
        Assert.Contains("fi-breadcrumbs", page);
        Assert.Contains("Posts created", page);
        Assert.Matches("fi-sidebar-item fi-active\">\\s*<a class=\"fi-sidebar-item-btn\" href=\"/admin/reports\"", page);
        Assert.Contains("fi-sidebar-item-badge\" aria-hidden=\"true\">1</span>", page);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("/admin/no-such-page")).StatusCode);
    }

    [Fact]
    public async Task Chart_filters_reload_data_through_the_live_widget()
    {
        var browser = await app.SignUp("panel-chart@example.test");
        var chart = (await LiveDriver.On(browser, "/admin")).First(c => (string?)c.Memo["name"] == "panel::widget" && (string?)c.Data["WidgetType"] == typeof(SampleApp.Panel.Widgets.PostsChart).FullName);
        Assert.Equal(HttpStatusCode.OK, (await chart.Set(new { Filter = "month" }, ("Refresh", []))).StatusCode);
        Assert.Equal(30, Labels(chart.Html));
        await chart.Set(new { Filter = "unknown" }, ("Refresh", []));
        Assert.Equal(7, Labels(chart.Html));
        Assert.Equal("week", (string?)chart.Data["Filter"]);
        static int Labels(string html)
        {
            var json = System.Text.RegularExpressions.Regex.Match(html, "<script type=\"application/json\" data-fi-chart>(.*?)</script>").Groups[1].Value;
            return JsonDocument.Parse(json).RootElement.GetProperty("data").GetProperty("labels").GetArrayLength();
        }
    }

    [Fact]
    public async Task Database_notifications_list_mark_read_and_stay_private()
    {
        var owner = await app.SignUp("panel-bell@example.test");
        var other = await app.SignUp("panel-bell-other@example.test");
        var (user, stranger) = await app.Run(async () => (await User.Where(u => u.Email == "panel-bell@example.test").FirstOrFail(), await User.Where(u => u.Email == "panel-bell-other@example.test").FirstOrFail()));
        await app.Run(() => PanelNotification.Make().Title("Report ready").Body("Your weekly report").Warning()
            .Actions(DotBlaze.Notifications.NotificationAction.Make("open").Label("Open").Url("/admin/reports").MarkAsRead()).SendToDatabase(user));
        await app.Run(() => PanelNotification.Make().Title("Foreign").SendToDatabase(stranger));
        var foreignId = await app.Run(async () => (await stranger.Notifications().First())!.Id);

        var bell = await LiveDriver.Find(owner, "/admin", "panel::database-notifications");
        await bell.Call("Refresh");
        Assert.Contains("Report ready", bell.Html);
        Assert.Contains("Notifications (1 unread)", bell.Html);
        Assert.DoesNotContain("Foreign", bell.Html);
        Assert.NotEqual(HttpStatusCode.OK, (await bell.Call("Remove", foreignId)).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await bell.Call("MarkAsRead", foreignId)).StatusCode);
        var id = await app.Run(async () => (await user.Notifications().First())!.Id);
        await bell.Call("Open", id, "open");
        Assert.Equal("/admin/reports", bell.Effects.GetProperty("redirect").GetString());
        Assert.Equal(0, await app.Run(() => user.UnreadNotifications().Count()));
        await bell.Call("MarkAsUnread", id);
        await bell.Call("MarkAllAsRead");
        Assert.Equal(0, await app.Run(() => user.UnreadNotifications().Count()));
        var cleared = await bell.Call("ClearAll"); Assert.True(cleared.IsSuccessStatusCode, await cleared.Content.ReadAsStringAsync());
        Assert.Contains("No notifications", bell.Html);
        Assert.Equal(1, await app.Run(() => stranger.Notifications().Count()));
        _ = other;
    }

    sealed class SalesReport : DotBlaze.Panel.Pages.Page;
    sealed class WideWidget : Widget { public override string ColumnSpan => "3"; }
    sealed class FullWidget : Widget { public override string ColumnSpan => "full"; }
    sealed class BadWidget : Widget { public override string ColumnSpan => "13"; }
}

static class NavigationTestExtensions
{
    /// <summary>Marks a navigation item active (as the panel does for the current page).</summary>
    public static NavigationItem Copy2(this NavigationItem item, bool active)
    {
        typeof(NavigationItem).GetProperty(nameof(NavigationItem.IsActive))!.SetValue(item, active);
        return item;
    }
}
