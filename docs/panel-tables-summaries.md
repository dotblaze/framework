# Summaries

Attach an aggregate to a column to display totals or ranges at the bottom of the table.

```csharp
TextColumn.Make("Price").Money("USD").Summarize(Sum.Make().Money("USD"), Average.Make().Label("Avg"));
TextColumn.Make("Rating").Summarize(Range.Make(), Count.Make());
```

Summarizers are in `DotBlaze.Tables.Columns.Summarizers`. The footer shows the current page and all records (filters
included); grouped tables also show a subtotal per group. Database columns are summarized with SQL aggregates.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/tables-dark.png">
  <img src="images/panel/tables.png" alt="Tables: Column types, inline editing, summaries and grouping.">
</picture>

[View ProductsTable.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/ProductsTable.cs)
