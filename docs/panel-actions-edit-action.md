# Edit action

Add an edit action to each row. To edit ordinary resource fields alongside the table, use a slide-over.

```csharp
table.RecordActions(EditAction.Make().Modal().SlideOver());
```

The server checks `CanEdit` before saving. Use `EditAction.Make()` for the full edit page, including uploads and relationship repeaters.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/edit-dark.png">
  <img src="images/panel/edit.png" alt="Edit page: The same schema filled with the record.">
</picture>

[View ShowcaseTaskResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Actions/ShowcaseTaskResource.cs)
