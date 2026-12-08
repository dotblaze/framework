# Restore action

Restore a soft-deleted record from the trash. Implement `ISoftDeletes` on the model and add `t.SoftDeletes()` in its migration.

```csharp
table.Filters(TrashedFilter.Make())
     .RecordActions(DeleteAction.Make(), RestoreAction.Make())
     .ToolbarActions(BulkActionGroup.Make(RestoreBulkAction.Make()));
```

Switch the filter to trashed records and choose Restore. Panel checks `CanRestore` before restoring the row. It appears in the normal list again if it still matches the other active filters.

[View ShowcaseTaskResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Actions/ShowcaseTaskResource.cs)
