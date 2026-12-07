# Panel tables

A resource's list page is a table: columns, filters, search, sorting, summaries, grouping and pagination. You configure it in
the resource's `Table()` method, usually in a separate class:

```csharp
public override Table<Product> Table(Table<Product> table) => ProductsTable.Configure(table);
```

```csharp
public static class ProductsTable
{
    public static Table<Product> Configure(Table<Product> table) => table
        .Columns(
            TextColumn.Make("Name").Searchable().Sortable(),
            TextColumn.Make("Price").Money("USD").Sortable(),
            ToggleColumn.Make("IsVisible").Label("Visible")
        )
        .Filters(SelectFilter.Make("Status").Options(Product.Statuses))
        .RecordActions(EditAction.Make(), DeleteAction.Make())
        .ToolbarActions(DeleteBulkAction.Make());
}
```

The sample app's **Showcase** group (`samples/SampleApp/app/Panel/Resources/Showcase/Tables`) uses every feature on this page.

Tables are live: search, filters, sorting, page size and grouping update without a page reload, and the page size, group and
column searches are kept in the URL (`?perPage=25&group=Category&search.Sku=SKU-1`). Without JavaScript the toolbar is a plain
GET form, so search, sorting, pagination, page size and grouping still work.

## Columns

Columns live in `DotBlaze.Tables.Columns`. The name is a property path (`"Author.Name"` works); the label defaults to the
name split into words.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/tables-dark.png">
  <img src="images/panel/tables.png" alt="A table with column types, inline editing, summaries and pagination">
</picture>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/tables-empty-dark.png">
  <img src="images/panel/tables-empty.png" alt="The empty state with a call to action">
</picture>

### Common options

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

### Text column

```csharp
TextColumn.Make("Status").Badge().Color(state => state as string == "published" ? "success" : "gray")
    .Icon(state => state as string == "published" ? "heroicon-o-check-circle" : null);
TextColumn.Make("Name").Description(record => ((Product)record).Sku);          // below; or position: "above"
TextColumn.Make("Body").Limit(80);                                             // or .Words(12), .LineClamp(2)
TextColumn.Make("CreatedAt").DateTime();                                       // .Date(), .Time(), .Since()
TextColumn.Make("Price").Money("EUR");                                         // .Numeric(2)
TextColumn.Make("Rating").Numeric(1).Prefix("★ ").Suffix(" / 5");
TextColumn.Make("Tags").Badge().Separator(",").LimitList(3);                    // lists: .ListWithLineBreaks(), .Bulleted()
TextColumn.Make("Description").Markdown();                                      // or .Html() (sanitized)
TextColumn.Make("Sku").Copyable().FontFamily("mono").Size("sm").Weight("bold");
```

Colors are `primary`, `gray`, `success`, `warning`, `danger`, `info` (or any color registered in the panel). HTML is
sanitized to a small set of formatting tags without attributes.

### Icon column

```csharp
IconColumn.Make("IsFeatured").Boolean();                                        // check / x
IconColumn.Make("IsFeatured").Boolean().TrueIcon("heroicon-s-star").FalseColor("gray");
IconColumn.Make("Status").Icon(state => state as string == "draft" ? "heroicon-o-pencil" : "heroicon-o-check")
    .Color(state => state as string == "draft" ? "warning" : "success").Size("lg");
```

### Image column

```csharp
ImageColumn.Make("Avatar").Circular().ImageSize(40);
ImageColumn.Make("CoverPath").Disk("public").Square().DefaultImageUrl("/images/placeholder.png");
ImageColumn.Make("Photos").Circular().Stacked().Limit(3).LimitedRemainingText();
```

Values are URLs (`https://` or site-relative), `data:image/...` URLs, or paths on the column's disk.

### Color column

```csharp
ColorColumn.Make("Color").Copyable();
```

### Editable columns

Select, toggle, checkbox and text input columns save as soon as the value changes. The value goes to the page's

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/tables-columns-dark.png">
  <img src="images/panel/tables-columns.png" alt="The column manager dropdown">
</picture>
`UpdateColumnState(record, column, value)`, which only accepts editable columns of the table, loads the record through the
resource's query (so it is scoped like the rest of the resource), checks `CanEdit`, validates, converts and saves.

```csharp
SelectColumn.Make("Status").Options(Product.Statuses).SelectablePlaceholder(null);
ToggleColumn.Make("IsVisible").OnColor("success");
CheckboxColumn.Make("IsFeatured");
TextInputColumn.Make("Stock").Numeric().Rules("required", "integer", "min:0");
TextInputColumn.Make("Name").Rule(value => value.Contains('<') ? "No HTML, please." : null)
    .Disabled(record => ((Product)record).Status == "archived")
    .AfterStateUpdated(async (record, state) => await Cache.Forget("catalog"));
```

Rules: `required`, `numeric`, `integer`, `email`, `url`, `in:a,b`, `min:n`, `max:n`. `UpdateStateUsing(...)` saves the value
yourself (for computed columns). Tables with custom data (`Records(...)`) do not support editable columns.

### Custom columns

Subclass `Column` (or `TextColumn`) and add a view at `Views/Panel/Columns/{TypeName}.cshtml`, or give any column a view:

```csharp
TextColumn.Make("Progress").View("/Views/Panel/Columns/Progress.cshtml");
```

The view's model is a `CellView` (`Column`, `Record`, `RecordId`, `Live`). Encode every value (Razor does this for `@value`).

## Filters

Filters live in `DotBlaze.Tables.Filters`.

```csharp
SelectFilter.Make("Status").Options(Product.Statuses);
SelectFilter.Make("Category").Options(Product.Categories).Multiple().Searchable();
SelectFilter.Make("Owner").Options(owners).Query<Product>((query, values) => query.Where(p => values.Contains(p.Owner)));

TernaryFilter.Make("IsVisible").TrueLabel("Visible only").FalseLabel("Hidden only");
TernaryFilter.Make("PublishedAt").Label("Published").Nullable();                 // filled / blank
TernaryFilter.Make("Stock").Label("In stock").Queries<Product>(
    @true: q => q.Where(p => p.Stock > 0), @false: q => q.Where(p => p.Stock == 0));

Filter.Make("IsFeatured").Toggle();                                              // or .Checkbox()
Filter.Make("LowStock").Checkbox().Query<Product>(q => q.Where(p => p.Stock < 10));
Filter.Make("PriceRange").Columns(2)
    .Schema(TextInput.Make("MinPrice").Numeric(), TextInput.Make("MaxPrice").Numeric())
    .Query<Product>((query, data) => double.TryParse(data.GetValueOrDefault("MinPrice"), out var min) ? query.Where(p => p.Price >= min) : query)
    .IndicateUsing(data => data.GetValueOrDefault("MinPrice") is { Length: > 0 } min ? [$"From {min}"] : []);
```

Schema filter field names must be unique across the table's filters. Filters can have defaults (`.Default("draft")`), be
hidden, or span the form (`.ColumnSpanFull()`). Active filters are listed above the table as badges that remove them.
Every filter value is validated against the filter's options before it reaches the query.

### Query builder

```csharp
QueryBuilder.Make().Constraints(
    TextConstraint.Make("Name"),
    NumberConstraint.Make("Price"),
    DateConstraint.Make("PublishedAt").Label("Published at"),
    BooleanConstraint.Make("IsFeatured"),
    SelectConstraint.Make("Category").Options(Product.Categories)
).ColumnSpanFull();
```

Users add rules (all rules of a group must match) and OR groups. Only the declared constraints and their operators are
accepted, and values are passed to the database as parameters. The query builder needs a live table.

### Filter layouts

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/tables-filters-dark.png">
  <img src="images/panel/tables-filters.png" alt="Filters in a dropdown with the active-count badge">
</picture>

```csharp
table.Filters([...], FiltersLayout.AboveContent);   // Dropdown (default), AboveContent, AboveContentCollapsible, BeforeContent, AfterContent
table.FiltersFormColumns(2);
table.DeferFilters();                               // apply with an "Apply filters" button
```

## Table options

```csharp
table
    .Heading("Catalog").Description("All products")
    .ModifyQueryUsing(query => query.Where(p => !p.IsArchived))
    .DefaultSort("Name", "desc")
    .Paginated(25).PaginationPageOptions(10, 25, 50, Table<Product>.AllRecords)
    .Striped()
    .Poll("10s")
    .RecordUrl(product => $"/admin/products/{product.Id}/edit")
    .RecordClasses(product => product.Stock == 0 ? "fi-ta-row-muted" : null)
    .SearchPlaceholder("Search products")
    .ColumnManager(false);
```

### Empty state

```csharp
table.EmptyStateHeading("No products yet")
    .EmptyStateDescription("Create your first product.")
    .EmptyStateIcon("heroicon-o-shopping-bag")
    .EmptyStateActions(CreateAction.Make(),
        Action.Make("seed").Label("Seed demo data").Handle((_, _) => DemoSeeder.Seed()));
```

Without a heading the empty state reads "No records found". Custom actions run only when `Authorize(...)` allows them, or
when the user can create records.

### Summaries

```csharp
TextColumn.Make("Price").Money("USD").Summarize(Sum.Make().Money("USD"), Average.Make().Label("Avg"));
TextColumn.Make("Rating").Summarize(Range.Make(), Count.Make());
```

Summarizers are in `DotBlaze.Tables.Columns.Summarizers`. The footer shows the current page and all records (filters
included); grouped tables also show a subtotal per group. Database columns are summarized with SQL aggregates.

### Grouping

```csharp
table.Groups(
        Group.Make("Category").Collapsible().GetTitleFromRecordUsing(record => ((Product)record).CategoryName),
        Group.Make("PublishedAt").Label("Published").Date())
    .DefaultGroup("Category");
```

Users pick a group and direction in the toolbar (`GroupingSettingsHidden()` hides the picker).

### Content layout

Instead of rows, records can be cards built from `Split`, `Stack` and `Panel` (namespace `DotBlaze.Tables.Columns.Layout`):

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/tables-gallery-dark.png">
  <img src="images/panel/tables-gallery.png" alt="A grid content layout">
</picture>

```csharp
table.Columns(
        Split.Make(
            ImageColumn.Make("Image").Circular().Grow(false),
            Stack.Make(TextColumn.Make("Name").Weight("bold"), TextColumn.Make("Sku").Color("gray")),
            TextColumn.Make("Price").Money("USD").AlignEnd()
        ).From("md"),
        Panel.Make(TextColumn.Make("Description").Markdown()).Collapsible())
    .ContentGrid(md: 2, xl: 3);
```

### Custom data

A table can show records that do not come from the database:

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/tables-custom-query-dark.png">
  <img src="images/panel/tables-custom-query.png" alt="A table fed by a custom query">
</picture>

```csharp
table.Records(() => supplier.Items());                  // or .Records(state => ...) to use search/filters yourself
```

Search, sorting, filters (`Filter.Records(...)` for custom ones), summaries and pagination then run in memory.

## Relation managers

Relation manager tables use the same column views, including editable columns (saved through the relation manager, so the
record must belong to the relationship). Filters, grouping and summaries are not shown in relation managers yet.
