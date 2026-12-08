# Actions

A row action acts on one record. Bulk actions appear in the toolbar once the reader selects records.

```csharp
table.RecordActions(ViewAction.Make(), EditAction.Make(), DeleteAction.Make())
     .ToolbarActions(BulkActionGroup.Make(DeleteBulkAction.Make()));
```

Declare actions in `DotBlaze.Actions`. Resource policies govern the built-in actions. See [grouping actions](panel-actions-grouping-actions.md) to put less frequent commands into a menu.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/actions-bulk-dark.png">
  <img src="images/panel/actions-bulk.png" alt="Bulk selection with a bulk action bar">
</picture>

[View ProductsTable.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/ProductsTable.cs)
