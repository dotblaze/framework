# Color entry

- [Options and behavior](#options-and-behavior)

Show a color swatch for a saved color and optionally let the reader copy its value.

Add this entry to `schema.Components(...)` in the resource’s `Infolist()` method.

```csharp
ColorEntry.Make("Color").Copyable();
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/entry-color-dark.png">
  <img src="images/panel/entry-color.png" width="267" alt="Color entry rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
ColorEntry.Make("Color").Copyable()   // hex, rgb(), hsl(), oklch(); anything else is not rendered
```

[View SchemaDemoResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Schemas/SchemaDemoResource.cs)
