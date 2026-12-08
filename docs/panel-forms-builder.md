# Builder

- [Options and behavior](#options-and-behavior)

Give authors a choice of block types when items in a collection have different fields.

Pass this field to `schema.Components(...)` in the resource’s `Form()` method.

```csharp
Builder.Make("Blocks").Blocks(
    Block.Make("heading").Icon("o-h1").Label(data => data.GetValueOrDefault("Content")).Schema(
        TextInput.Make("Content").Required(), Select.Make("Level").Options(new Dictionary<string, string> { ["h2"] = "Heading 2", ["h3"] = "Heading 3" }).Default("h2")).Columns(2),
    Block.Make("paragraph").Icon("o-bars-3-bottom-left").Schema(Textarea.Make("Content").Required().Rows(3)),
    Block.Make("image").Icon("o-photo").Schema(TextInput.Make("Url").Url().Required(), TextInput.Make("Alt").Label("Alt text"))
).Cloneable().MaxItems(10).ColumnSpanFull();
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/field-blocks-dark.png">
  <img src="images/panel/field-blocks.png" width="848" alt="Blocks field rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

A builder is a repeater whose items each use one of several block schemas.

```csharp
Builder.Make("Content").Blocks(
    Block.Make("heading").Icon("o-h1").Label(data => data.GetValueOrDefault("Content"))
        .Schema(TextInput.Make("Content").Required(), Select.Make("Level").Options(levels)).Columns(2),
    Block.Make("paragraph").Icon("o-bars-3-bottom-left").Schema(Textarea.Make("Content").Required()),
    Block.Make("image").Schema(TextInput.Make("Url").Url().Required()).MaxItems(3)
).Cloneable().Collapsed().BlockNumbers().MaxItems(10);
```

Builder state is stored as `[{"type":"heading","data":{"Content":"Intro","Level":"h2"}}]`. Unknown block types are rejected, and so are blocks beyond their `MaxItems`.

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
