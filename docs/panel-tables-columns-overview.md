# Tables columns

Set up columns in the resource table using `DotBlaze.Tables.Columns`. Each column reads a property path such as `Name` or `Author.Name`. Eager-load the relation for a nested path.

```csharp
TextColumn.Make("Name")
    .Label("Product")
    .Sortable()                       // click the header to sort
    .Searchable()                     // included in the table search
    .Toggleable()                     // can be hidden in the column manager
    .Toggleable(isToggledHiddenByDefault: true)
    .AlignEnd()                       // AlignStart / AlignCenter / AlignEnd
    .Width("12rem")
    .Grow(false)                      // in a Split layout
    .Wrap()
    .Tooltip("The product name")      // or .Tooltip(record => ...)
    .Placeholder("No name")           // shown for empty states
    .Hidden(!showNames)               // or .Visible(...)
    .ExtraAttributes(new Dictionary<string, string> { ["data-test"] = "name" })
    .Url(record => $"/products/{((Product)record).Id}").OpenUrlInNewTab();
```

- `State(record => ...)` computes the column's value instead of reading the property; `FormatStateUsing(state => ...)`
  changes how a value is displayed.
- `Sortable<TextColumn, Product>((query, descending) => ...)` and `Searchable<TextColumn, Product>((query, term) => ...)`
  customize sorting and search. A custom search is combined with the other searchable columns with OR.
- `Searchable(isIndividual: true)` adds a search box under the header (for this column only);
  `Searchable(isIndividual: true, isGlobal: false)` removes the column from the table search. Individual search needs a
  column name without dots.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/tables-dark.png">
  <img src="images/panel/tables.png" alt="Tables: Column types, inline editing, summaries and grouping.">
</picture>

[View ProductsTable.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/ProductsTable.cs)
