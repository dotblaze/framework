# Icons

Customize the icons used by the panel shell from a single provider.

Override any built-in icon by its alias:

```csharp
panel.Icons(new Dictionary<string, string>
{
    [PanelIconAlias.SidebarCollapseButton] = "heroicon-o-chevron-double-left",
    [PanelIconAlias.TopbarOpenDatabaseNotificationsButton] = "heroicon-o-inbox",
});
```

The aliases are in `DotBlaze.Panel.PanelIconAlias`. They cover sidebar, topbar, user menu, theme switcher and
notification icons.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/sidebar-collapsed-dark.png">
  <img src="images/panel/sidebar-collapsed.png" alt="Sidebar collapsed to icons">
</picture>
