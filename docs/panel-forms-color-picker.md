# Color picker

- [Options and behavior](#options-and-behavior)

Use a color picker for a stored CSS color. Choose the format your application expects to read back.

Pass this field to `schema.Components(...)` in the resource’s `Form()` method.

```csharp
ColorPicker.Make("Color").Hint("hex");
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/field-color-dark.png">
  <img src="images/panel/field-color.png" width="412" alt="Color field rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
ColorPicker.Make("Color");          // #rrggbb
ColorPicker.Make("Accent").Rgb();   // or .Rgba(), .Hsl()
```

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
