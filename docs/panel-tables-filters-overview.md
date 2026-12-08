# Tables filters

Add filters to a resource table to narrow the records returned by its scoped query.

```csharp
table.Filters(
    SelectFilter.Make("Status").Options(Product.Statuses),
    TernaryFilter.Make("IsVisible").TrueLabel("Visible").FalseLabel("Hidden")
);
```

Import `DotBlaze.Tables.Filters`. Readers can combine filters and clear them from the active filter badges. Use a [filter layout](panel-tables-filters-filter-layout.md) to move the controls out of the dropdown.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/tables-filters-dark.png">
  <img src="images/panel/tables-filters.png" alt="Filters in a dropdown with the active-count badge">
</picture>

[View ProductsTable.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/ProductsTable.cs)
