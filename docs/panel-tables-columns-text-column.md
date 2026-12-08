# Text column

- [Options and behavior](#options-and-behavior)

Display a value, add a description, or format a date, price or list. Formatting changes the display while the underlying record keeps its original value.

Add this column to the resource’s `table.Columns(...)` configuration.

```csharp
TextColumn.Make("Name").Searchable().Sortable().Weight("medium")
    .Description(record => ((CatalogProduct)record).Sku);
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/column-name-dark.png">
  <img src="images/panel/column-name.png" width="105" alt="Name column rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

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

[View ProductsTable.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/ProductsTable.cs)
