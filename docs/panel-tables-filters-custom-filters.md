# Custom filters

Build a filter from a checkbox or a schema of fields. The query callback receives the state of those fields.

```csharp
Filter.Make("IsFeatured").Toggle();                                              // or .Checkbox()
Filter.Make("LowStock").Checkbox().Query<Product>(q => q.Where(p => p.Stock < 10));
Filter.Make("PriceRange").Columns(2)
    .Schema(TextInput.Make("MinPrice").Numeric(), TextInput.Make("MaxPrice").Numeric())
    .Query<Product>((query, data) => double.TryParse(data.GetValueOrDefault("MinPrice"), out var min) ? query.Where(p => p.Price >= min) : query)
    .IndicateUsing(data => data.GetValueOrDefault("MinPrice") is { Length: > 0 } min ? [$"From {min}"] : []);
```

Give fields unique names across filters and validate or parse values before applying a query. `IndicateUsing` supplies the active filter badge.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/tables-filters-dark.png">
  <img src="images/panel/tables-filters.png" alt="Filters in a dropdown with the active-count badge">
</picture>

[View ProductsTable.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/ProductsTable.cs)
