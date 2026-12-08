# Layout

Build a card grid from the same columns used in a conventional table.

Instead of rows, records can be cards built from `Split`, `Stack` and `Panel` (namespace `DotBlaze.Tables.Columns.Layout`):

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

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/tables-gallery-dark.png">
  <img src="images/panel/tables-gallery.png" alt="A grid content layout">
</picture>

[View ProductGalleryResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/ProductGalleryResource.cs)
