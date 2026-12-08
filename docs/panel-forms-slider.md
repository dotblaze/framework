# Slider

- [Options and behavior](#options-and-behavior)

Set the numeric range and step to define selectable positions. A dual slider stores both endpoints.

Pass this field to `schema.Components(...)` in the resource’s `Form()` method.

```csharp
Slider.Make("Rating").Range(0, 10).Step(1).Tooltips().Pips();
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/field-rating-dark.png">
  <img src="images/panel/field-rating.png" width="412" alt="Rating field rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
Slider.Make("Rating").Range(0, 10).Step(1).Tooltips().Pips();
Slider.Make("PriceRange").Range(0, 1000).Step(50).Dual();   // stored as ["200","800"]
```

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
