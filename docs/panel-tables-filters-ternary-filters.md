# Ternary filters

Offer three choices: all records, records matching a condition and records matching its opposite.

```csharp
TernaryFilter.Make("IsVisible").TrueLabel("Visible only").FalseLabel("Hidden only");
TernaryFilter.Make("PublishedAt").Label("Published").Nullable();                 // filled / blank
TernaryFilter.Make("Stock").Label("In stock").Queries<Product>(
    @true: q => q.Where(p => p.Stock > 0), @false: q => q.Where(p => p.Stock == 0));
```

Use `Nullable()` for filled versus blank values, or supply two query callbacks for a condition such as stock availability.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/tables-filters-dark.png">
  <img src="images/panel/tables-filters.png" alt="Filters in a dropdown with the active-count badge">
</picture>

[View ProductsTable.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/ProductsTable.cs)
