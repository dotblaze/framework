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

Display a read-only model value, with formatting for dates, amounts and lists. [Read the text entry guide](panel-infolists-text-entry.md).

## Icon entry

Map a boolean or state to an icon so readers can distinguish values at a glance. [Read the icon entry guide](panel-infolists-icon-entry.md).

## Image entry

Display a stored image on the record’s view page. Choose the disk for relative paths or use a URL. [Read the image entry guide](panel-infolists-image-entry.md).

## Color entry

Show a color swatch for a saved color and optionally let the reader copy its value. [Read the color entry guide](panel-infolists-color-entry.md).

## Code entry

Present code or structured text in a read-only block. [Read the code entry guide](panel-infolists-code-entry.md).

## Key-value entry

Show the keys and values of a dictionary together. [Read the key-value entry guide](panel-infolists-key-value-entry.md).

## Repeatable entry

Render one set of child entries per item in a list. The state path of each child is relative to that item. [Read the repeatable entry guide](panel-infolists-repeatable-entry.md).

## Custom entries

Supply a Blade view to control how a value appears on the record page. [Read the custom entries guide](panel-infolists-custom-entries.md).
