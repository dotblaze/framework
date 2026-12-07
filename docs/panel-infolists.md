# Panel infolists

A resource's view page shows its **infolist**: entries that read values from the record, arranged with the same layout
components as forms ([panel-schemas.md](panel-schemas.md)). Entries not inside a section are placed in a card; a view
page made only of sections/tabs shows them directly. The grid has 2 columns unless the schema sets `Columns(...)`.

```csharp
public override Schema Infolist(Schema schema) => schema.Components(
    Section.Make("Profile").Aside().Schema(
        TextEntry.Make("Name").Weight("semibold"),
        TextEntry.Make("Email").Icon("heroicon-m-envelope").Copyable()),
    Tabs.Make("Details", Tab.Make("Data").Schema(KeyValueEntry.Make("Settings"))));
```

## Common options

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/infolist-dark.png">
  <img src="images/panel/infolist.png" alt="An infolist with sections, tabs, badges, copyable text, color and icon entries">
</picture>

```csharp
TextEntry.Make("Author.Name")          // property path
    .Label("Author").HiddenLabel().InlineLabel()
    .Placeholder("Unknown")            // shown when empty
    .Default("n/a")                    // value used when empty
    .HelperText("Shown below the value")
    .Hint("Public").HintIcon("heroicon-m-information-circle", "tooltip").HintColor("info")
    .Tooltip("On hover")
    .State(record => ((Post)record).Tags.Count)   // compute the value
    .FormatStateUsing(state => $"#{state}")
    .Url(record => $"/users/{((Post)record).UserId}", openInNewTab: true)
    .ColumnSpan(2).VisibleWhen(values => values["Status"] == "published")
```

## Text entry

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

## Icon entry

```csharp
IconEntry.Make("IsActive").Boolean()                       // check / x in success / danger
IconEntry.Make("IsActive").TrueIcon("heroicon-o-bolt").FalseColor("gray")
IconEntry.Make("Status").Icon(s => s switch { "draft" => "heroicon-o-pencil", _ => "heroicon-o-check" })
    .Color(s => s is "draft" ? "warning" : "success").Size("xl")
```

## Image entry

```csharp
ImageEntry.Make("CoverPath").Disk("public")                 // stored paths use the disk's URL
ImageEntry.Make("Avatar").Circular().ImageSize("3rem")       // .Square(), .ImageHeight("8rem"), .ImageWidth(...)
ImageEntry.Make("Photos").Stacked().Limit(3).LimitedRemainingText()
ImageEntry.Make("Logo").DefaultImageUrl("/images/placeholder.png")
```

Values can be a path, a URL, a list or a JSON array of strings. Only http(s), root-relative and raster `data:image/`
URLs are rendered.

## Color entry

```csharp
ColorEntry.Make("Color").Copyable()   // hex, rgb(), hsl(), oklch(); anything else is not rendered
```

## Code entry

```csharp
CodeEntry.Make("Payload").Language("json").Copyable().MaxHeight("20rem")   // JSON is pretty-printed; objects are serialized
```

## Key-value entry

```csharp
KeyValueEntry.Make("Settings").KeyLabel("Setting").ValueLabel("Value")   // a dictionary or a JSON object
```

## Repeatable entry

Child entries are rendered for every item of a list property or a JSON array of objects; their names are read
from each item.

```csharp
RepeatableEntry.Make("Comments").Schema(
    TextEntry.Make("Author.Name"), TextEntry.Make("Body").ColumnSpan(2)).Columns(3).Grid(2)
RepeatableEntry.Make("Milestones").Table().Schema(TextEntry.Make("Title"), TextEntry.Make("Date").Date())
RepeatableEntry.Make("Comments").Contained(false)
```

## Custom entries

Subclass `Entry<TSelf>` and give it a view. `SchemaViews.EntryStart/EntryEnd` render the label, hint, tooltip and
helper text like the built-in entries.

```csharp
public sealed class ProgressEntry : Entry<ProgressEntry>
{
    ProgressEntry(string name) : base(name) { this.View("/resources/views/panel/progress-entry.cshtml"); }
    public static ProgressEntry Make(string name) => new(name);
}
```

```cshtml
@model DotBlaze.Panel.ComponentView
@{ var entry = (ProgressEntry)Model.Component; var value = entry.State(Model.Schema.Record!); }
@DotBlaze.Panel.SchemaViews.EntryStart(Model, "progress")
<progress max="100" value="@value"></progress>
@DotBlaze.Panel.SchemaViews.EntryEnd(Model)
```

Without a view, a custom entry renders like the default `Entry` view (label and formatted value).
