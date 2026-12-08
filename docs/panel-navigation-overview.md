# Navigation

- [Groups and items](#groups-and-items)
- [Resource navigation](#resource-navigation)
- [Sidebar, top navigation and breadcrumbs](#sidebar-top-navigation-and-breadcrumbs)

Organize resources and custom links in the panel sidebar.

<a name="groups-and-items"></a>

## Groups and items

Resources and pages are listed in the sidebar automatically. Groups appear in the order you declare them:

```csharp
panel.NavigationGroups(
        NavigationGroup.Make("Insights").Icon("heroicon-o-chart-bar"),
        NavigationGroup.Make("Help").Collapsed(),
        "Settings")                                   // a plain label works too
    .NavigationItems(
        NavigationItem.Make("Docs").Url("https://example.com/docs", openInNewTab: true)
            .Icon("heroicon-o-book-open").Group("Help").Sort(1).Badge("New", "success"));
```

Groups are collapsible by default, and their state is remembered in the browser. Use `CollapsibleNavigationGroups(false)`
to turn that off. Navigation item URLs must be relative or `http(s)`.

<a name="resource-navigation"></a>

## Resource navigation

```csharp
public override string? NavigationIcon => "heroicon-o-document-text";
public override string? ActiveNavigationIcon => "heroicon-s-document-text";
public override string? NavigationGroup => "Content";
public override int NavigationSort => 1;
public override string NavigationLabel => "Articles";
public override async Task<string?> GetNavigationBadge() => (await Post.Where(p => p.Draft).Count()).ToString();
public override string? NavigationBadgeColor => "warning";
public override bool ShouldRegisterNavigation => true;
```

The same members exist on custom pages.

<a name="sidebar-top-navigation-and-breadcrumbs"></a>

## Sidebar, top navigation and breadcrumbs

```csharp
panel.SidebarCollapsibleOnDesktop()        // collapse to icons; the state is remembered
     .SidebarFullyCollapsibleOnDesktop()   // or hide the sidebar completely
     .SidebarWidth("18rem").CollapsedSidebarWidth("4.5rem")
     .TopNavigation()                      // horizontal navigation in the topbar instead of a sidebar
     .Breadcrumbs(false)
     .Navigation(false);                   // no navigation at all
```

Under 1024px the sidebar becomes a drawer, opened with the "Open sidebar" button.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/navigation-groups-dark.png">
  <img src="images/panel/navigation-groups.png" alt="Collapsible navigation groups with icons and a badge">
</picture>
