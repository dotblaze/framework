# Filter layout

Place the filter form above, beside or after the results. Deferred filters let the reader finish selecting values before applying them.

```csharp
table.Filters([SelectFilter.Make("Status").Options(Product.Statuses)], FiltersLayout.AboveContent);   // Dropdown (default), AboveContent, AboveContentCollapsible, BeforeContent, AfterContent
table.FiltersFormColumns(2);
table.DeferFilters();                               // apply with an "Apply filters" button
```

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/tables-filters-dark.png">
  <img src="images/panel/tables-filters.png" alt="Filters in a dropdown with the active-count badge">
</picture>

[View ProductsTable.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/ProductsTable.cs)
