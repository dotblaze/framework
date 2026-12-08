# CSS hooks

Load an application stylesheet after the panel stylesheet, then target the markup’s public classes.

```csharp
panel.Theme("/css/admin-theme.css");
```

```css
.fi-header-heading {
    letter-spacing: -0.025em;
}

.fi-sidebar {
    border-inline-end: 1px solid var(--fi-divider);
}
```

The markup uses Filament's `fi-*` classes, so you can restyle the panel from a theme stylesheet. The main hooks are:
`fi-body`, `fi-layout`, `fi-sidebar`, `fi-sidebar-nav`, `fi-sidebar-group`, `fi-sidebar-item`, `fi-sidebar-item-badge`,
`fi-topbar`, `fi-main`, `fi-page`, `fi-header`, `fi-header-heading`, `fi-breadcrumbs`, `fi-user-menu`,
`fi-theme-switcher`, `fi-wi`, `fi-wi-stats-overview`, `fi-wi-chart`, `fi-wi-account`, `fi-no` (toasts),
`fi-no-notification`, `fi-topbar-database-notifications`, `fi-badge` and `fi-avatar`. Body modifiers include
`fi-body-has-top-navigation` and `fi-sidebar-collapsed`.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/sidebar-collapsed-dark.png">
  <img src="images/panel/sidebar-collapsed.png" alt="Sidebar collapsed to icons">
</picture>
