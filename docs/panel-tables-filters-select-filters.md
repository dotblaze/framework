# Select filters

Limit results to predefined choices. Enable multiple selection when several values should match.

```csharp
SelectFilter.Make("Status").Options(Product.Statuses);
SelectFilter.Make("Category").Options(Product.Categories).Multiple().Searchable();
SelectFilter.Make("Owner").Options(owners).Query<Product>((query, values) => query.Where(p => values.Contains(p.Owner)));
```

Option keys must match the values used by the query. Use a custom query to filter on a different property.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/tables-filters-dark.png">
  <img src="images/panel/tables-filters.png" alt="Filters in a dropdown with the active-count badge">
</picture>

[View ProductsTable.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/ProductsTable.cs)
