# Custom data

Supply records yourself when the data comes from an external service or an in-memory collection.

A table can show records that do not come from the database:

```csharp
table.Records(() => supplier.Items());                  // or .Records(state => ...) to use search/filters yourself
```

Search, sorting, filters (`Filter.Records(...)` for custom ones), summaries and pagination then run in memory.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/tables-custom-query-dark.png">
  <img src="images/panel/tables-custom-query.png" alt="A table fed by a custom query">
</picture>

[View SupplierCatalogResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/SupplierCatalogResource.cs)
