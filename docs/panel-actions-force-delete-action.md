# Force-delete action

Allow permanent deletion only for users permitted to remove the record permanently.

```csharp
table.Filters(TrashedFilter.Make())
     .RecordActions(ForceDeleteAction.Make());
```

For soft-deleting models, choose **Only trashed** to find the row. Confirming the action permanently removes it. Override `CanForceDelete` to restrict this operation separately from ordinary deletion.

[View ShowcaseTaskResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Actions/ShowcaseTaskResource.cs)
