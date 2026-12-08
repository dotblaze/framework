# Code editor

Use a code editor for multiline source text. Set the language to communicate the expected syntax. Validate any structured value before consuming it.

Pass this field to `schema.Components(...)` in the resource’s `Form()` method.

```csharp
CodeEditor.Make("Snippet").Language("JSON");
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/field-snippet-dark.png">
  <img src="images/panel/field-snippet.png" width="848" alt="Snippet field rendered by SampleApp">
</picture>

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
