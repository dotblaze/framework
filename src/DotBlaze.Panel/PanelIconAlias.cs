namespace DotBlaze.Panel;

/// <summary>
/// The icon aliases used by the panel shell, like Filament's PanelsIconAlias. Replace one with
/// <c>Panel.Icons(new Dictionary&lt;string, string&gt; { [PanelIconAlias.TopbarOpenDatabaseNotificationsButton] = "heroicon-o-inbox" })</c>.
/// </summary>
public static class PanelIconAlias
{
    public const string SidebarCollapseButton = "panels::sidebar.collapse-button";
    public const string SidebarExpandButton = "panels::sidebar.expand-button";
    public const string SidebarGroupCollapseButton = "panels::sidebar.group.collapse-button";
    public const string TopbarOpenSidebarButton = "panels::topbar.open-sidebar-button";
    public const string TopbarCloseSidebarButton = "panels::topbar.close-sidebar-button";
    public const string TopbarOpenDatabaseNotificationsButton = "panels::topbar.open-database-notifications-button";
    public const string UserMenuProfileItem = "panels::user-menu.profile-item";
    public const string UserMenuLogoutButton = "panels::user-menu.logout-button";
    public const string ThemeSwitcherLightButton = "panels::theme-switcher.light-button";
    public const string ThemeSwitcherDarkButton = "panels::theme-switcher.dark-button";
    public const string ThemeSwitcherSystemButton = "panels::theme-switcher.system-button";
    public const string BreadcrumbsSeparator = "panels::breadcrumbs.separator";
    public const string PagesDashboardNavigationItem = "panels::pages.dashboard.navigation-item";
    public const string TenantSwitchItem = "panels::tenant-menu.switch-item";
    public const string BackToApplication = "panels::sidebar.back-to-application";
    public const string NotificationsCloseButton = "notifications::notification.close-button";
    public const string NotificationsSuccess = "notifications::notification.success";
    public const string NotificationsDanger = "notifications::notification.danger";
    public const string NotificationsWarning = "notifications::notification.warning";
    public const string NotificationsInfo = "notifications::notification.info";
    public const string DatabaseNotificationsEmptyState = "notifications::database.modal.empty-state";
    public const string WidgetsAccountLogoutButton = "widgets::account-widget.logout-button";
    public const string WidgetsInfoDocumentation = "widgets::filament-info-widget.open-documentation-button";

    /// <summary>The icon each alias stands for unless the panel replaces it.</summary>
    public static readonly IReadOnlyDictionary<string, string> Defaults = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [SidebarCollapseButton] = "heroicon-o-chevron-left", [SidebarExpandButton] = "heroicon-o-chevron-right",
        [SidebarGroupCollapseButton] = "heroicon-m-chevron-up", [TopbarOpenSidebarButton] = "heroicon-o-bars-3",
        [TopbarCloseSidebarButton] = "heroicon-o-x-mark", [TopbarOpenDatabaseNotificationsButton] = "heroicon-o-bell",
        [UserMenuProfileItem] = "heroicon-m-user-circle", [UserMenuLogoutButton] = "heroicon-m-arrow-left-on-rectangle",
        [ThemeSwitcherLightButton] = "heroicon-m-sun", [ThemeSwitcherDarkButton] = "heroicon-m-moon", [ThemeSwitcherSystemButton] = "heroicon-m-computer-desktop",
        [BreadcrumbsSeparator] = "heroicon-m-chevron-right", [PagesDashboardNavigationItem] = "heroicon-o-home",
        [TenantSwitchItem] = "heroicon-o-arrows-right-left", [BackToApplication] = "heroicon-m-arrow-uturn-left",
        [NotificationsCloseButton] = "heroicon-m-x-mark", [NotificationsSuccess] = "heroicon-o-check-circle",
        [NotificationsDanger] = "heroicon-o-x-circle", [NotificationsWarning] = "heroicon-o-exclamation-circle",
        [NotificationsInfo] = "heroicon-o-information-circle", [DatabaseNotificationsEmptyState] = "heroicon-o-bell-slash",
        [WidgetsAccountLogoutButton] = "heroicon-m-arrow-left-on-rectangle", [WidgetsInfoDocumentation] = "heroicon-m-book-open",
    };
}
