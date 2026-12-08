# Text input column

- [Options and behavior](#options-and-behavior)

Edit a value without opening the record form. Match numeric input to the model property and declare server-side validation rules.

Add this column to the resource’s `table.Columns(...)` configuration.

```csharp
TextInputColumn.Make("Stock").Numeric().Rules("required", "integer", "min:0", "max:100000").Sortable().Width("7rem")
    .Summarize(Sum.Make().Label("In stock"));
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/column-stock-dark.png">
  <img src="images/panel/column-stock.png" width="153" alt="Stock column rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
TextInputColumn.Make("Stock").Numeric().Rules("required", "integer", "min:0");
TextInputColumn.Make("Name").Rule(value => value.Contains('<') ? "No HTML, please." : null)
    .Disabled(record => ((Product)record).Status == "archived")
    .AfterStateUpdated(async (record, state) => await Cache.Forget("catalog"));
```

Add the column to `table.Columns(...)`. On change, `UpdateColumnState` resolves the record through the scoped resource query, checks `CanEdit`, validates the value and saves it. Editable columns require a model-backed table.

[View ProductsTable.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/ProductsTable.cs)
