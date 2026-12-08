# Select

- [Options and behavior](#options-and-behavior)

Offer a controlled set of options. Option keys are submitted as values and the labels are shown to the reader.

Pass this field to `schema.Components(...)` in the resource’s `Form()` method.

```csharp
Select.Make("Category").Options(new Dictionary<string, string>
{
    ["hardware"] = "Hardware", ["software"] = "Software", ["service"] = "Service",
}).Required().Live();
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/field-category-dark.png">
  <img src="images/panel/field-category.png" width="412" alt="Category field rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
Select.Make("Category").Options(new Dictionary<string, string> { ["a"] = "Alpha", ["b"] = "Beta" });
Select.Make("Country").Searchable().SearchPromptText("Type a country").NoSearchResultsMessage("No countries.");
Select.Make("Technologies").Multiple().Options(() => LoadTechnologies()).MaxItems(3);
Select.Make("City").Options(state => Cities(state["Country"]));     // options that depend on other fields
Select.Make("Status").Options<PostStatus>();                       // from an enum
Select.Make("Plan").Native().DisablePlaceholderSelection();
Select.Make("Owner").DisableOptionWhen((value, label) => value == "system");
```

A multiple select stores a JSON array. All option fields reject values that are not in their options.

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
