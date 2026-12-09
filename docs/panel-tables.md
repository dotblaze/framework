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

Set up columns in the resource table using `DotBlaze.Tables.Columns`. Each column reads a property path such as `Name` or `Author.Name`. Eager-load the relation for a nested path. [Read the overview guide](panel-tables-columns-overview.md).

### Text column

Display a value, add a description, or format a date, price or list. Formatting changes the display while the underlying record keeps its original value. [Read the text column guide](panel-tables-columns-text-column.md).

### Icon column

Use a boolean icon for a two-state value, or map each status to an icon and color. [Read the icon column guide](panel-tables-columns-icon-column.md).

### Image column

Display an avatar, cover or stack of photos. Use a storage disk for paths saved by a file upload field. [Read the image column guide](panel-tables-columns-image-column.md).

<a name="map-column"></a>
### Map column

Use `MapColumn` from `DotBlaze.Tables.Columns` to show a read-only point preview:

```csharp
MapColumn.Make("Location").MapWidth(200).MapHeight(120).DefaultZoom(13);
```

The state is a JSON point (`{"lat":-6.1754,"lng":106.8272}`) or `null`. Empty points show the configured default center without a marker. Use `DefaultCenter(latitude, longitude)` to choose that center and `Tiles(url, attribution, maxZoom)` to change the tile provider. Previews support map navigation, not inline coordinate editing, and load their assets only when visible.

See [map fields](panel-forms.md#maps) for editing, [map entries](panel-infolists.md#map-entries) for detail pages, and [assets, privacy and provider configuration](panel-forms.md#map-providers). The sample app's **Showcase → Maps** resource demonstrates this column.

### Color column

Render a stored color value as a swatch. Enable copying when readers need the exact value. [Read the color column guide](panel-tables-columns-color-column.md).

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

Use a Blade cell view when the built-in formatting options cannot express the content. [Read the custom columns guide](panel-tables-columns-custom-columns.md).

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

Expose a small set of allowed conditions when readers need to combine several rules. [Read the query builder guide](panel-tables-filters-query-builder.md).

### Filter layouts

Place the filter form above, beside or after the results. Deferred filters let the reader finish selecting values before applying them. [Read the filter layout guide](panel-tables-filters-filter-layout.md).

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

Tell readers why the list is empty and give them an appropriate first action. [Read the empty state guide](panel-tables-empty-state.md).

### Summaries

Attach an aggregate to a column to display totals or ranges at the bottom of the table. [Read the summaries guide](panel-tables-summaries.md).

### Grouping

Group rows by a category or calendar date so readers can compare similar records. [Read the grouping rows guide](panel-tables-grouping-rows.md).

### Content layout

Build a card grid from the same columns used in a conventional table. [Read the layout guide](panel-tables-layout.md).

### Custom data

Supply records yourself when the data comes from an external service or an in-memory collection. [Read the custom data guide](panel-tables-custom-data.md).

## Relation managers

Relation manager tables use the same column views, including editable columns (saved through the relation manager, so the
record must belong to the relationship). Filters, grouping and summaries are not shown in relation managers yet.
