# Clusters

Panel currently groups resources and pages in the sidebar. It has no cluster type with its own route prefix or subnavigation.

```csharp
panel.NavigationGroups(NavigationGroup.Make("Publishing").Icon("heroicon-o-document-text"));

// On each resource or custom page in this group
public override string NavigationGroup => "Publishing";
```

Assign the same group name to Posts, Categories and Tags. Use `NavigationSort` on each resource to order the entries. The group can collapse in the sidebar. Registration and access policies are configured separately.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/navigation-groups-dark.png">
  <img src="images/panel/navigation-groups.png" alt="Collapsible navigation groups with icons and a badge">
</picture>
