# Text entry

- [Options and behavior](#options-and-behavior)

Display a read-only model value, with formatting for dates, amounts and lists.

Add this entry to `schema.Components(...)` in the resource’s `Infolist()` method.

```csharp
TextEntry.Make("Name").Weight("semibold").Size("md").Hint("Display name").HintIcon("heroicon-m-information-circle", "Shown on cards");
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/entry-text-dark.png">
  <img src="images/panel/entry-text.png" width="260" alt="Name entry rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

```csharp
TextEntry.Make("Status").Badge().Color(state => state is "published" ? "success" : "gray")
TextEntry.Make("Status").Icon(state => state is "draft" ? "heroicon-m-pencil" : null).IconPosition("after").IconColor("warning")
TextEntry.Make("Body").Limit(100)            // or .Words(20), .LineClamp(3)
TextEntry.Make("Tags").Separator(",").Badge().LimitList(3, expandable: true)
TextEntry.Make("Emails").ListWithLineBreaks()   // or .Bulleted()
TextEntry.Make("CreatedAt").Date()            // .DateTime(), .Time(), .Date("dd/MM/yyyy"), .Since()
TextEntry.Make("Price").Money("usd")          // .Money("eur", divideBy: 100), .Numeric(2)
TextEntry.Make("Weight").Prefix("~").Suffix(" kg")
TextEntry.Make("Title").Size("lg").Weight("bold").FontFamily("mono")
TextEntry.Make("Body").Html()                 // sanitized HTML
TextEntry.Make("Body").Markdown()             // raw HTML stripped, then sanitized
TextEntry.Make("ApiKey").Copyable(message: "Copied!")
```

[View SchemaDemoResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Schemas/SchemaDemoResource.cs)
