# Render hooks

Use a render hook to insert markup at a defined point in the shell. Register the callback in the panel provider. Keep user-supplied values encoded.

```csharp
panel.RenderHook(PanelsRenderHook.TopbarEnd, () => new HtmlString("<span class=\"env\">staging</span>"));
```

Available hooks: `HeadStart`, `HeadEnd`, `BodyStart`, `BodyEnd`, `SidebarNavStart`, `SidebarNavEnd`, `SidebarFooter`,
`TopbarStart`, `TopbarEnd`, `UserMenuBefore`, `UserMenuAfter`, `UserMenuProfileBefore`, `UserMenuProfileAfter`,
`GlobalSearchBefore`, `GlobalSearch`, `GlobalSearchAfter`, `DatabaseNotificationsBefore`, `ContentStart`, `ContentEnd`,
`PageStart`, `PageEnd`, `PageHeaderActionsBefore`, `PageHeaderActionsAfter`, `PageHeaderWidgetsBefore`,
`PageHeaderWidgetsAfter`, `PageFooterWidgetsBefore`, `PageFooterWidgetsAfter` and `FooterStart`.
