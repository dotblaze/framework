# Image entry

- [Options and behavior](#options-and-behavior)

Display a stored image on the record’s view page. Choose the disk for relative paths or use a URL.

Add this entry to `schema.Components(...)` in the resource’s `Infolist()` method.

```csharp
ImageEntry.Make("AvatarUrl").Label("Avatar").Circular().ImageSize("4rem").Placeholder("No avatar");
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/entry-image-dark.png">
  <img src="images/panel/entry-image.png" width="259" alt="The Avatar entry displays No avatar for a missing image">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
ImageEntry.Make("CoverPath").Disk("public")                 // stored paths use the disk's URL
ImageEntry.Make("Avatar").Circular().ImageSize("3rem")       // .Square(), .ImageHeight("8rem"), .ImageWidth(...)
ImageEntry.Make("Photos").Stacked().Limit(3).LimitedRemainingText()
ImageEntry.Make("Logo").DefaultImageUrl("/images/placeholder.png")
```

Values can be a path, a URL, a list or a JSON array of strings. Only http(s), root-relative and raster `data:image/`
URLs are rendered.

[View SchemaDemoResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Schemas/SchemaDemoResource.cs)
