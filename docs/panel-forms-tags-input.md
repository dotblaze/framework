# Tags input

- [Options and behavior](#options-and-behavior)

Accept a list of short strings. Suggestions speed up common entries and split keys determine when a tag is added.

Pass this field to `schema.Components(...)` in the resource’s `Form()` method.

```csharp
TagsInput.Make("Tags").Suggestions("alpha", "beta", "stable").SplitKeys(",", "Tab").MaxItems(10);
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/field-tags-dark.png">
  <img src="images/panel/field-tags.png" width="412" alt="Tags field rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
TagsInput.Make("Tags").Suggestions("alpha", "beta").SplitKeys(",", "Tab").MaxItems(10).Reorderable();
TagsInput.Make("Keywords").Separator(",").Color("success");   // stored as "a,b" instead of JSON
```

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
