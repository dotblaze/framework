# Grouping rows

Group rows by a category or calendar date so readers can compare similar records.

```csharp
table.Groups(
        Group.Make("Category").Collapsible().GetTitleFromRecordUsing(record => ((Product)record).CategoryName),
        Group.Make("PublishedAt").Label("Published").Date())
    .DefaultGroup("Category");
```

Users pick a group and direction in the toolbar (`GroupingSettingsHidden()` hides the picker).

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/tables-dark.png">
  <img src="images/panel/tables.png" alt="Tables: Column types, inline editing, summaries and grouping.">
</picture>

[View ProductsTable.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/ProductsTable.cs)
