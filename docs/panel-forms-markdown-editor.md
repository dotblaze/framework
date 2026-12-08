# Markdown editor

- [Options and behavior](#options-and-behavior)

Let authors write Markdown and inspect a preview before saving.

Pass this field to `schema.Components(...)` in the resource’s `Form()` method.

```csharp
MarkdownEditor.Make("Notes");
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/field-notes-dark.png">
  <img src="images/panel/field-notes.png" width="848" alt="Notes field rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

The editor has a toolbar and Write and Preview tabs. It stores Markdown text.

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
