# Select column

- [Options and behavior](#options-and-behavior)

Offer a fixed list of valid states directly in the table. The dictionary keys are the stored values and the labels appear in the menu.

Add this column to the resource’s `table.Columns(...)` configuration.

```csharp
SelectColumn.Make("Status").Options(CatalogProduct.Statuses).SelectablePlaceholder(null).Sortable();
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/column-status-dark.png">
  <img src="images/panel/column-status.png" width="169" alt="Status column rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
SelectColumn.Make("Status").Options(Product.Statuses).SelectablePlaceholder(null);
```

Add the column to `table.Columns(...)`. On change, `UpdateColumnState` resolves the record through the scoped resource query, checks `CanEdit`, validates the value and saves it. Editable columns require a model-backed table.

[View ProductsTable.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/ProductsTable.cs)
