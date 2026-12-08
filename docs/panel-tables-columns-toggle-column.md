# Toggle column

- [Options and behavior](#options-and-behavior)

Let an editor switch a boolean on or off in the row. The example uses the success color for a visible record.

Add this column to the resource’s `table.Columns(...)` configuration.

```csharp
ToggleColumn.Make("IsVisible").Label("Visible");
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/column-isvisible-dark.png">
  <img src="images/panel/column-isvisible.png" width="69" alt="IsVisible column rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
ToggleColumn.Make("IsVisible").OnColor("success");
```

Add the column to `table.Columns(...)`. On change, `UpdateColumnState` resolves the record through the scoped resource query, checks `CanEdit`, validates the value and saves it. Editable columns require a model-backed table.

[View ProductsTable.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/ProductsTable.cs)
