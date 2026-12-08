# Color column

- [Options and behavior](#options-and-behavior)

Render a stored color value as a swatch. Enable copying when readers need the exact value.

Add this column to the resource’s `table.Columns(...)` configuration.

```csharp
ColorColumn.Make("Color").Copyable().Toggleable();
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/column-color-dark.png">
  <img src="images/panel/column-color.png" width="65" alt="Color column rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
ColorColumn.Make("Color").Copyable();
```

[View ProductsTable.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/ProductsTable.cs)
