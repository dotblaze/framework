# File upload

- [Options and behavior](#options-and-behavior)

Choose a storage disk and directory, then restrict the type and size of accepted files. `MaxSize` is measured in kilobytes.

Pass this field to `schema.Components(...)` in the resource’s `Form()` method.

```csharp
FileUpload.Make("Cover").Image().Disk("public").Directory("showcase").MaxSize(2048).Downloadable();
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/field-cover-dark.png">
  <img src="images/panel/field-cover.png" width="412" alt="Cover field rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
FileUpload.Make("Cover").Image().Disk("public").Directory("covers").MaxSize(2048).Downloadable();
FileUpload.Make("Attachments").Multiple().Reorderable().MaxFiles(5).AcceptedFileTypes("application/pdf", "image/png");
```

A single upload persists its storage path. For multiple files, bind a JSON string or list with a suitable converter. The server verifies retained paths against the record when editing. See [upload storage and validation](panel.md#uploads-and-repeaters).

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
