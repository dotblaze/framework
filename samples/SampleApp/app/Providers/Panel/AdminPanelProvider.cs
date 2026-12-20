using DotBlaze.Panel;
using DotBlaze.Panel.Navigation;
using DotBlaze.Support.Colors;
using DotBlaze.Widgets;
using SampleApp.Models;
using SampleApp.Panel.Widgets;

namespace SampleApp.Providers.Panel;

public sealed class AdminPanelProvider : PanelProvider
{
    public override DotBlaze.Panel.Panel Panel(DotBlaze.Panel.Panel panel) => panel
        .Id("admin")
        .Theme("~/css/studio.css")
        .Path("admin")
        .Plugin(Workspaces.TeamPanel.Manager())
        .GlobalSearch()
        .Plugin(new DotBlaze.Panel.SavedFilters.SavedFiltersPlugin())
        .Login()
        .Registration()
        .PasswordReset()
        .EmailVerification()
        .EmailChangeVerification()
        .BrandName("Sample workspace")
        .Theme(PanelTheme.Default)
        .Colors(new { primary = Color.Indigo, gray = Color.Zinc })
        // Newly registered users can start verification. Resources and queued jobs require verified email.
        .Access(_ => Task.FromResult(Auth.User<User>() is { } user &&
            (user.EmailVerifiedAt is not null || Route.CurrentRouteName() == "panel.admin.auth.register.store")))
        .MultiFactorAuthentication()
        .DiscoverResources(typeof(AdminPanelProvider).Assembly, "SampleApp.Panel.Resources")
        .DiscoverPages(typeof(AdminPanelProvider).Assembly, "SampleApp.Panel.Pages")
        .Widgets(typeof(AccountWidget), typeof(PanelInfoWidget), typeof(PostStats), typeof(PostsChart), typeof(PostCoversChart), typeof(LatestPosts))
        .NavigationGroups(NavigationGroup.Make("Insights"), NavigationGroup.Make("Help").Collapsed())
        .NavigationItems(
            NavigationItem.Make("Notifications").Url("/notifications").Icon("heroicon-o-envelope").Group("Help").Sort(1),
            NavigationItem.Make("Back to the site").Url("/").Icon("heroicon-o-arrow-uturn-left").Group("Help").Sort(2))
        .UserMenuItems(MenuItem.Make().Label("Settings").Icon("heroicon-m-cog-6-tooth").Url("/settings"))
        .Profile()
        .SidebarCollapsibleOnDesktop()
        .DatabaseNotifications()
        .DatabaseNotificationsPolling("30s")
        .BroadcastNotifications();
}
