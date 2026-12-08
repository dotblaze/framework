# Rich editor

- [Options and behavior](#options-and-behavior)

Offer rich text controls when the stored value is HTML. Choose toolbar buttons to match the formatting your application renders.

Pass this field to `schema.Components(...)` in the resource’s `Form()` method.

```csharp
RichEditor.Make("Content").ToolbarButtons("bold", "italic", "underline", "strike", "link", "h2", "h3", "blockquote", "bulletList", "orderedList", "undo", "redo");
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/field-content-dark.png">
  <img src="images/panel/field-content.png" width="848" alt="Content field rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
RichEditor.Make("Content")
    .ToolbarButtons("bold", "italic", "underline", "strike", "link", "h2", "h3", "blockquote", "bulletList", "orderedList", "codeBlock", "undo", "redo");
RichEditor.Make("Summary").DisableToolbarButtons("link");
```

The editor stores HTML. `HtmlSanitizer.Sanitize` keeps only formatting tags and safe links. `script` and `style` elements are removed along with their content, and so are event attributes and `javascript:` URLs. Render the stored HTML only after it has been sanitized.

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
