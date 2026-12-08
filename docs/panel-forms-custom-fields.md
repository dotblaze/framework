# Custom fields

- [Implementation](#implementation)

Define a reusable field when an application-specific control needs its own value conversion, validation and Blade markup.

Pass this field to `schema.Components(...)` in the resource’s `Form()` method.

```csharp
StarRating.Make("Stars").Stars(5).HelperText("A custom Field<T> with its own view.");
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/field-stars-dark.png">
  <img src="images/panel/field-stars.png" width="412" alt="Stars field rendered by SampleApp">
</picture>

<a name="implementation"></a>

## Implementation

Subclass `Field<TSelf>`, set the field's options and validation, and point it at a Blade view:

```csharp
public sealed class StarRating : Field<StarRating>
{
    StarRating(string name) : base(name) { InputType = "star-rating"; DefaultValue = "0"; }
    public static StarRating Make(string name) => new StarRating(name).View("/app/Panel/Fields/StarRating.blade.html");
    public int StarCount { get; private set; } = 5;
    public StarRating Stars(int count) { StarCount = count; return this; }
    public override Type ItemValueType => typeof(int);
    protected override string? ValidateValue(string value, IReadOnlyDictionary<string, string> state) =>
        int.TryParse(value, out var stars) && stars >= 0 && stars <= StarCount ? null : Message("stars", $"Choose up to {StarCount} stars.");
}
```

```html
@inherits DotBlaze.DotBlazePage<TModel>
@model DotBlaze.Panel.ComponentView
@using DotBlaze.Panel
@csharp var field = (StarRating)Model.Component; @endcsharp
{{ PanelFields.FieldStart(Model, labelFor: false) }}
<div role="radiogroup" aria-labelledby="{{ Model.Id }}-label">
    @for (var star = 1; star <= field.StarCount; star++)
        @csharp(var id = Model.Id + "-" + star)
        {{ PanelFields.Control(Model, "input").Attr("id", id).Attr("type", "radio").Attr("value", star).Attr("checked", Model.Value == star.ToString()) }}
        <label for="{{ id }}">&#9733;</label>
    @endfor
</div>
{{ PanelFields.FieldEnd(Model) }}
```

`PanelFields.Control` builds an input that already has the field's `id`, `name`, `live:model` binding, `required`, `disabled` and ARIA attributes. `FieldStart` and `FieldEnd` render the label, hint, helper text and error. If you don't call `.View(...)`, the panel looks for `/Views/Panel/Components/{ClassName}.blade.html`.

To convert values, override `ReadValue` (model to state), `ConvertValue` (state to model) and `IsEmpty`. A field that keeps a list or an object in state can use `FieldState.ToList`/`FromList` and `ToObject`/`FromObject`.

[View StarRating.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/StarRating.cs)
