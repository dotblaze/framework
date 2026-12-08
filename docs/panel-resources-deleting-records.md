# Deleting records

Place a delete action on a row and a bulk action in the toolbar if users may delete a selection.

```csharp
table.RecordActions(DeleteAction.Make())
     .ToolbarActions(BulkActionGroup.Make(DeleteBulkAction.Make()));
```

The row action asks for confirmation. A model implementing `ISoftDeletes` is moved to the trash. A model without soft deletes is removed permanently. Panel checks delete permission for each selected record before committing a bulk deletion. See [Restore action](panel-actions-restore-action.md) to manage the trash.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/delete-modal-dark.png">
  <img src="images/panel/delete-modal.png" alt="Confirmation modal: Destructive actions ask first.">
</picture>
