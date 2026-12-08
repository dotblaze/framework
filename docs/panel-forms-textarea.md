# Textarea

- [Options and behavior](#options-and-behavior)

Use a textarea for multiline plain text. `Rows` sets its initial height, `Autosize` grows it with the content, and `MaxLength` bounds the value.

Pass this field to `schema.Components(...)` in the resource’s `Form()` method.

```csharp
Textarea.Make("Description").Autosize().Rows(3).MaxLength(2000).ColumnSpanFull();
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/field-description-dark.png">
  <img src="images/panel/field-description.png" width="848" alt="Description field rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
Textarea.Make("Description").Rows(4).Autosize().MaxLength(2000);
```

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
