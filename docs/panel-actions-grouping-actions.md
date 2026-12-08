# Grouping actions

Group related commands in a dropdown to keep the row or header compact.

```csharp
table.RecordActions(
    ViewAction.Make(), EditAction.Make(),
    ActionGroup.Make(ReplicateAction.Make(), DeleteAction.Make()));   // ellipsis-vertical dropdown

ActionGroup.Make(...).Label("More").Button().Icon("heroicon-m-chevron-down", "after").DropdownPlacement("bottom-start");
```

Groups work in table rows and in page headers. Items are authorized one by one; a group with no allowed items is hidden.
The dropdown is keyboard accessible (arrow keys, Esc) and positioned so table scrolling does not clip it.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/actions-row-menu-dark.png">
  <img src="images/panel/actions-row-menu.png" alt="A grouped row menu with a destructive action">
</picture>

[View ShowcaseTaskResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Actions/ShowcaseTaskResource.cs)
