# Image column

- [Options and behavior](#options-and-behavior)

Display an avatar, cover or stack of photos. Use a storage disk for paths saved by a file upload field.

Add this column to the resource’s `table.Columns(...)` configuration.

```csharp
ImageColumn.Make("Image").Label("").Circular().ImageSize(36).Toggleable();
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/column-image-dark.png">
  <img src="images/panel/column-image.png" width="64" alt="Image column rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
ImageColumn.Make("Avatar").Circular().ImageSize(40);
ImageColumn.Make("CoverPath").Disk("public").Square().DefaultImageUrl("/images/placeholder.png");
ImageColumn.Make("Photos").Circular().Stacked().Limit(3).LimitedRemainingText();
```

Values are URLs (`https://` or site-relative), `data:image/...` URLs, or paths on the column's disk.

[View ProductsTable.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/ProductsTable.cs)
