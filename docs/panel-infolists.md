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

## Media entry

`MediaEntry` displays a read-only gallery of mixed attachments. Clicking an item opens the shared lightbox used by [media widgets](panel-widgets-media-widgets.md). It also works with standalone infolists.

```csharp
using DotBlaze.Infolists.Components;
using DotBlaze.Support.Media;

MediaEntry.Make("Attachments").Label("Files").Disk("public");
// Or map an authorized relation/query to items rather than storing JSON:
MediaEntry.Make("Files").State(record => new MediaItem[] {
    new() { Url = "/media/photo.png", Name = "Photo", MimeType = "image/png", Caption = "Front view" },
    new() { Path = "documents/guide.pdf", Name = "Guide.pdf", MimeType = "application/pdf" }
}).Disk("public");
```

State accepts `IEnumerable<MediaItem>`, a JSON array string, `JsonElement`, or a serializable array of item objects. A JSON-cast property can use `List<MediaItem>`. Each item needs exactly one `Url` or `Path`; optional fields are `Name`, `MimeType`, `ThumbnailUrl`, `Caption`, and `Size` (bytes). JSON property names are case-insensitive. Empty state uses the usual `.Placeholder(...)`.

Use root-relative or absolute HTTP(S) URLs. `Path` is a relative storage key, resolved using `.Disk(...)` (or the default disk). Private attachments should use authorized endpoints or temporary URLs supplied by application code, **not a public disk URL**. Gallery visibility does not authorize access to the file itself.

The gallery supports up to 200 items and 1 MB of JSON. MIME type controls preview selection; missing/unsupported types use the download fallback. HTML and SVG are not embedded as documents. See [viewer support and limits](panel-widgets-media-widgets.md#viewer-support-and-limits) for PDF/text limits, browser formats and cross-origin requirements.

## Color entry

Show a color swatch for a saved color and optionally let the reader copy its value. [Read the color entry guide](panel-infolists-color-entry.md).

## Code entry

Present code or structured text in a read-only block. [Read the code entry guide](panel-infolists-code-entry.md).

## Key-value entry

Show the keys and values of a dictionary together. [Read the key-value entry guide](panel-infolists-key-value-entry.md).

## Repeatable entry

Render one set of child entries per item in a list. The state path of each child is relative to that item. [Read the repeatable entry guide](panel-infolists-repeatable-entry.md).

<a name="map-entries"></a>
## Map entries

Use `MapEntry` and `GeoJsonEntry` from `DotBlaze.Infolists.Components` to display saved points and shapes:

```csharp
MapEntry.Make("Location").MapHeight(300).DefaultZoom(14);
GeoJsonEntry.Make("ServiceArea");
MapEntry.Make("Position").State(record => new {
    lat = ((Place)record).Latitude,
    lng = ((Place)record).Longitude
});
```

The last example is a schema excerpt: replace `Place` with your model containing `Latitude` and `Longitude`. Point state is a JSON object with `lat` and `lng`, or `null`; geometry state is a GeoJSON `FeatureCollection` of 2D Point, LineString and Polygon geometries.

Previews allow navigation but not editing. Empty points show the configured default center without a marker. Set `DefaultCenter(latitude, longitude)`, `DefaultZoom(zoom)` and `MapHeight(pixels)` to configure the initial view. `Tiles(url, attribution, maxZoom)` selects another tile provider.

Map assets load only when visible. Maps resize after tab, section or dialog changes and release resources when removed. Scroll-wheel zoom starts after a map click, rather than intercepting page scrolling. Leaflet does not replace `window.L`.

See [map fields](panel-forms.md#maps) for editing, [GeoJSON validation and limits](panel-forms.md#map-geojson), and [assets, privacy and provider configuration](panel-forms.md#map-providers). The sample app's **Showcase → Maps** resource demonstrates both entries.

## Custom entries

Supply a Blade view to control how a value appears on the record page. [Read the custom entries guide](panel-infolists-custom-entries.md).
