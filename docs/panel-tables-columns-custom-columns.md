# Custom columns

Use a Razor cell view when the built-in formatting options cannot express the content.

Subclass `Column` (or `TextColumn`) and add a view at `Views/Panel/Columns/{TypeName}.cshtml`, or give any column a view:

```csharp
TextColumn.Make("Progress").View("/Views/Panel/Columns/Progress.cshtml");
```

The view's model is a `CellView` (`Column`, `Record`, `RecordId`, `Live`). Encode every value (Razor does this for `@value`).

[View ProductsTable.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/ProductsTable.cs)
