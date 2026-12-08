# Checkbox column

- [Options and behavior](#options-and-behavior)

Use an inline checkbox for an editable boolean. Changing this checkbox saves the record. The selection checkbox for bulk actions serves a different purpose.

Add this column to the resource’s `table.Columns(...)` configuration.

```csharp
CheckboxColumn.Make("IsFeatured").Label("Featured").Toggleable();
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/column-isfeatured-dark.png">
  <img src="images/panel/column-isfeatured.png" width="81" alt="IsFeatured column rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
CheckboxColumn.Make("IsFeatured");
```

Add the column to `table.Columns(...)`. On change, `UpdateColumnState` resolves the record through the scoped resource query, checks `CanEdit`, validates the value and saves it. Editable columns require a model-backed table.

[View ProductsTable.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/ProductsTable.cs)
