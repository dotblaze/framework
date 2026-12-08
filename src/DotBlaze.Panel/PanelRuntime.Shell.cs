using DotBlaze.Panel.Navigation;
using DotBlaze.Widgets;
using Microsoft.Extensions.DependencyInjection;
using CustomPage = DotBlaze.Panel.Pages.Page;
using DashboardPage = DotBlaze.Panel.Pages.Dashboard;

namespace DotBlaze.Panel;

public sealed partial class PanelView
{
    /// <summary>The custom page (or dashboard) being shown; null on resource pages.</summary>
    public CustomPage? CustomPage { get; init; }
    /// <summary>The model of the custom page's view.</summary>
    public Pages.PageView? PageModel { get; set; }
}

public sealed partial class PanelRuntime
{
    /// <summary>The dashboard page: a registered Dashboard subclass, or the default one.</summary>
    internal Type DashboardType(PanelOptions options) => options.PageTypes.LastOrDefault(t => typeof(DashboardPage).IsAssignableFrom(t)) ?? typeof(DashboardPage);

    internal CustomPage CreatePage(Type type) => (CustomPage)ActivatorUtilities.CreateInstance(services, type);

    /// <summary>The custom pages (not the dashboard) the user may open.</summary>
    internal async Task<IReadOnlyList<CustomPage>> AccessiblePages(PanelOptions options)
    {
        var pages = new List<CustomPage>();
        if (options.HasTenancy && PanelContext.Current.Tenant is null) return pages;
        foreach (var type in options.PageTypes.Distinct().Where(t => !typeof(DashboardPage).IsAssignableFrom(t)))
        {
            var page = CreatePage(type);
            // Parameterized pages need an explicit link, not a sidebar URL with unresolved placeholders.
            if (!page.Slug.Contains('{') && await page.CanAccess()) pages.Add(page);
        }
        return pages;
    }

    /// <summary>Builds the dashboard or a custom page with its loaded widgets.</summary>
    internal async Task<PanelView> BuildPage(string panelId, string? pageKey)
    {
        var options = Options(panelId);
        var navigation = await Navigation(options);
        Type type;
        if (pageKey is null) type = DashboardType(options);
        else if (!options.PageRoutes.TryGetValue(pageKey, out var routed)) throw new AuthorizationException();
        else type = routed;
        if (options.HasTenancy && PanelContext.Current.Tenant is null && pageKey is not null) throw new AuthorizationException();
        var page = CreatePage(type);
        if (!await page.CanAccess()) throw new AuthorizationException();
        await page.Mount();
        var noTenant = options.HasTenancy && PanelContext.Current.Tenant is null;
        var widgets = noTenant || page is not DashboardPage dashboard ? [] : await LoadWidgets(dashboard.GetWidgets());
        var view = new PanelView { Options = options, Navigation = navigation, Widgets = widgets, CustomPage = page };
        view.PageModel = new Pages.PageView
        {
            Page = page, Panel = view, Widgets = widgets,
            HeaderWidgets = noTenant ? [] : await LoadWidgets(page.GetHeaderWidgets()),
            FooterWidgets = noTenant ? [] : await LoadWidgets(page.GetFooterWidgets()),
        };
        return view;
    }

    /// <summary>The widget types that may render through the live widget component on this panel.</summary>
    internal IReadOnlySet<Type> AllowedWidgetTypes(PanelOptions options)
    {
        var types = new HashSet<Type>(options.WidgetTypes);
        foreach (var type in options.PageTypes.Append(DashboardType(options)).Distinct())
        {
            var page = CreatePage(type);
            types.UnionWith(page.GetHeaderWidgets());
            types.UnionWith(page.GetFooterWidgets());
            if (page is DashboardPage dashboard) types.UnionWith(dashboard.GetWidgets());
        }
        return types;
    }

    /// <summary>Resolves and authorizes one widget for the live widget component.</summary>
    internal async Task<Widget> LiveWidget(string panelId, string typeName)
    {
        var options = Options(panelId);
        await Navigation(options);
        var type = AllowedWidgetTypes(options).FirstOrDefault(t => t.FullName == typeName) ?? throw new AuthorizationException();
        var widget = (Widget)(services.GetService(type) ?? ActivatorUtilities.CreateInstance(services, type));
        if (!await widget.CanView()) throw new AuthorizationException();
        return widget;
    }

    /// <summary>The sidebar: ungrouped items first (in a group with an empty label), then the groups in their declared order.</summary>
    internal async Task<IReadOnlyList<NavigationGroup>> NavigationGroups(PanelView view)
    {
        var options = view.Options;
        var request = accessor.HttpContext?.Request;
        var path = (request?.PathBase.Value ?? "") + (request?.Path.Value ?? "");
        string Local(string url) => url.StartsWith('/') ? (request?.PathBase.Value ?? "") + url : url;
        var items = new List<NavigationItem>();
        var dashboard = view.CustomPage is DashboardPage current ? current : CreatePage(DashboardType(options));
        if (dashboard.ShouldRegisterNavigation)
            items.Add(NavigationItem.Make(dashboard.NavigationLabel).Url(options.ContentRoot.Length == 0 ? "/" : options.ContentRoot)
                .Icon(dashboard.NavigationIcon == "heroicon-o-home" ? PanelIconAlias.PagesDashboardNavigationItem : dashboard.NavigationIcon)
                .ActiveIcon(dashboard.ActiveNavigationIcon).Group(dashboard.NavigationGroup).Sort(dashboard.NavigationSort)
                .IsActiveWhen(() => view.CustomPage is DashboardPage));
        if (options.HasTenancy)
            items.Add(NavigationItem.Make("Switch tenant").Url(options.Root).Icon(PanelIconAlias.TenantSwitchItem).Sort(-1).IsActiveWhen(() => false));
        foreach (var resource in view.Navigation.Where(r => r.ShouldRegisterNavigation))
        {
            var badge = await resource.GetNavigationBadge();
            items.Add(NavigationItem.Make(resource.NavigationLabel).Url(options.ResourceUrl(resource)).Icon(resource.NavigationIcon).ActiveIcon(resource.ActiveNavigationIcon)
                .Group(resource.NavigationGroup).Sort(resource.NavigationSort).Badge(badge, resource.NavigationBadgeColor).BadgeTooltip(resource.NavigationBadgeTooltip)
                .IsActiveWhen(() => view.Resource?.Slug == resource.Slug));
        }
        foreach (var page in await AccessiblePages(options))
        {
            if (!page.ShouldRegisterNavigation) continue;
            var type = page.GetType();
            items.Add(NavigationItem.Make(page.NavigationLabel).Url(options.ContentRoot + "/" + page.Slug).Icon(page.NavigationIcon).ActiveIcon(page.ActiveNavigationIcon)
                .Group(page.NavigationGroup).Sort(page.NavigationSort).Badge(await page.GetNavigationBadge(), page.NavigationBadgeColor).BadgeTooltip(page.NavigationBadgeTooltip)
                .IsActiveWhen(() => view.CustomPage?.GetType() == type));
        }
        foreach (var custom in options.NavigationItemList)
            if (custom.VisibleWhen?.Invoke() ?? true) items.Add(custom.Copy());

        foreach (var item in items)
        {
            if (item.UrlValue is { } url) item.Url(Local(url), item.OpensUrlInNewTab);
            item.IsActive = item.ActiveWhen?.Invoke() ?? (item.UrlValue is { } u && string.Equals(u.TrimEnd('/'), path.TrimEnd('/'), StringComparison.Ordinal));
        }

        var declared = options.NavigationGroupList;
        var order = declared.Select(g => g.LabelText).ToList();
        foreach (var name in items.Select(i => i.GroupName).OfType<string>()) if (!order.Contains(name)) order.Add(name);
        var groups = new List<NavigationGroup>();
        var ungrouped = items.Where(i => i.GroupName is null).OrderBy(i => i.SortValue).ToArray();
        if (ungrouped.Length > 0) groups.Add(NavigationGroup.Make("").Collapsible(false).With(ungrouped));
        foreach (var name in order)
        {
            var groupItems = items.Where(i => i.GroupName == name).OrderBy(i => i.SortValue).ToArray();
            if (groupItems.Length == 0) continue;
            var group = (declared.FirstOrDefault(g => g.LabelText == name) ?? NavigationGroup.Make(name)).With(groupItems);
            if (!options.HasCollapsibleNavigationGroups) group.Collapsible(false);
            groups.Add(group);
        }
        return groups;
    }
}
