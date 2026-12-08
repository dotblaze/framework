# Delete action

Add a confirmation step before deleting a row. Enable bulk deletion separately when readers may remove a selection.

```csharp
table.RecordActions(DeleteAction.Make())
     .ToolbarActions(BulkActionGroup.Make(DeleteBulkAction.Make()));
```

`CanDelete` controls each record. For an `ISoftDeletes` model the row moves to the trash. Use a [trashed filter](panel-actions-restore-action.md) to make it available for restoration.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/delete-modal-dark.png">
  <img src="images/panel/delete-modal.png" alt="Confirmation modal: Destructive actions ask first.">
</picture>

[View ShowcaseTaskResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Actions/ShowcaseTaskResource.cs)
