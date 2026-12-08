# Icon column

- [Options and behavior](#options-and-behavior)

Use a boolean icon for a two-state value, or map each status to an icon and color.

Add this column to the resource’s `table.Columns(...)` configuration.

```csharp
IconColumn.Make("InStock").Label("In stock").State(record => ((CatalogProduct)record).Stock > 0).Boolean()
    .Tooltip(record => ((CatalogProduct)record).Stock > 0 ? $"{((CatalogProduct)record).Stock} available" : "Sold out").AlignCenter();
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/column-instock-dark.png">
  <img src="images/panel/column-instock.png" width="74" alt="InStock column rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
IconColumn.Make("IsFeatured").Boolean();                                        // check / x
IconColumn.Make("IsFeatured").Boolean().TrueIcon("heroicon-s-star").FalseColor("gray");
IconColumn.Make("Status").Icon(state => state as string == "draft" ? "heroicon-o-pencil" : "heroicon-o-check")
    .Color(state => state as string == "draft" ? "warning" : "success").Size("lg");
```

[View ProductsTable.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/ProductsTable.cs)
