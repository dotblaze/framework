# Icon entry

- [Options and behavior](#options-and-behavior)

Map a boolean or state to an icon so readers can distinguish values at a glance.

Add this entry to `schema.Components(...)` in the resource’s `Infolist()` method.

```csharp
IconEntry.Make("IsFeatured").Label("Featured").Boolean();
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/entry-icon-dark.png">
  <img src="images/panel/entry-icon.png" width="268" alt="IsFeatured entry rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
IconEntry.Make("IsActive").Boolean()                       // check / x in success / danger
IconEntry.Make("IsActive").TrueIcon("heroicon-o-bolt").FalseColor("gray")
IconEntry.Make("Status").Icon(s => s switch { "draft" => "heroicon-o-pencil", _ => "heroicon-o-check" })
    .Color(s => s is "draft" ? "warning" : "success").Size("xl")
```

[View SchemaDemoResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Schemas/SchemaDemoResource.cs)
