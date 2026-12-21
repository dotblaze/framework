# Panel forms

Panel forms are built from fields in `DotBlaze.Forms.Components`. Each field has a fluent API in the Filament style: `TextInput.Make("Name").Required().MaxLength(100)`. A field works the same way on create and edit pages, in action modals, and inside repeater and builder items. The **Form showcase** resource in the sample app (`samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs`) demonstrates the form fields; map fields have their own **Showcase → Maps** resource.

```csharp
public override Schema Form(Schema schema) => schema.Columns(2).Components(
    TextInput.Make("Title").Required().MaxLength(200),
    Select.Make("Status").Options(new Dictionary<string, string> { ["draft"] = "Draft", ["published"] = "Published" }).Required(),
    RichEditor.Make("Body").ColumnSpanFull());
```

Form state is a set of strings, so each field converts its value. Lists and objects such as tags, key-value pairs, multiple selects, repeaters and builders are stored as JSON. Dates are stored in ISO format. Rich editor HTML is sanitized when it is read and again when it is saved.

<a name="maps"></a>
## Maps

Map components use Leaflet and OpenStreetMap, with a fluent API inspired by [FilamentMaps](https://github.com/certles/FilamentMaps). They work in Panel forms and standalone components. Assets are bundled locally and loaded only when a map becomes visible; no CDN scripts or API key are needed.

See also [map entries](panel-infolists.md#map-entries) and [map columns](panel-tables.md#map-column).

<a name="map-pickers"></a>
### Point and location pickers

```csharp
using DotBlaze.Forms.Components;

MapPicker.Make("MeetingPoint")
    .DefaultCenter(-6.1754, 106.8272).DefaultZoom(12)
    .MapHeight(400).CoordinateInputs();

LocationPicker.Make("Location")
    .AddressField("Address").CoordinateInputs().Required();
TextInput.Make("Address");
```

Point state is `{"lat":-6.1754,"lng":106.8272}` or `null`. String properties store JSON; JSON-compatible model properties and repeater values are supported too. Click the map or drag its marker. `CoordinateInputs()` adds keyboard-accessible coordinate controls. `Draggable(false)` and `ClickToPlace(false)` turn off individual interactions. Standard `Disabled()`, `ReadOnly()`, `Required()` and Live bindings apply.

`LocationPicker` adds an address search and **Use my location**. Search runs on Search/Enter, not on every keystroke. A result writes the point and optionally the declared address input; returned addresses are plain text. `Searchable(false)` and `LocateUser(false)` hide those controls. Geolocation requires browser permission and a secure context (HTTPS or localhost). Denial leaves manual selection available.

<a name="map-coordinates"></a>
### Separate coordinate fields

```csharp
MapPicker.Make("Position")
    .LatitudeField("Latitude").LongitudeField("Longitude")
    .CoordinateInputs();
TextInput.Make("Latitude").Numeric();
TextInput.Make("Longitude").Numeric();
```

Configure both targets. In a resource form the picker is virtual: no `Position` model property is needed. On edit it reads the coordinate fields; on save valid picker state writes declared, visible, editable targets before their validation. Disabled, read-only and hidden targets are not overwritten. Keep the coordinate fields and map in the same form/item scope. Nested repeater and builder items can use JSON point state or split coordinates. Each item reads and updates its own sibling fields. A split picker is virtual and is omitted from the stored item.

<a name="map-geojson"></a>
### GeoJSON

```csharp
GeoJsonPicker.Make("ServiceArea")
    .Shapes("polygon", "rectangle", "polyline", "marker")
    .MaxShapes(10).Searchable()
    .DefaultCenter(-6.1754, 106.8272).DefaultZoom(12);
```

Draw, edit and remove shapes using Leaflet.draw. State is a GeoJSON `FeatureCollection`; rectangles are axis-aligned Polygon rings. `Required()` rejects an empty collection. Only 2D Point, LineString and Polygon geometries are supported. Unsupported geometries are rejected, not silently removed. Polygon rings must close and coordinates must be finite and within longitude/latitude bounds.

Server limits: 1,000,000 JSON characters, depth 24, 1,000 features and 10,000 positions. `MaxShapes` can lower the feature limit. Duplicate JSON members, wrong value types and unsupported geometries fail validation. No GeoJSON properties are rendered as popup HTML.

<a name="map-providers"></a>
### Assets, privacy and providers

The default tile endpoint is `https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png`. Search uses `https://photon.komoot.io/api/`. These providers receive the browser's IP and the requested map area/search text. Do not send sensitive addresses to public services. Public services have usage policies and no application-specific availability guarantee; use a suitable hosted or self-hosted provider for production traffic.

```csharp
LocationPicker.Make("Location")
    .Tiles("https://tiles.example.com/{z}/{x}/{y}.png", "© Example", 18)
    .PhotonUrl("https://geocoder.example.com/api/");
```

`PhotonUrl` must return Photon-compatible GeoJSON and allow browser CORS. Attribution is rendered as text, not HTML. Custom provider URLs must be absolute HTTP(S) without credentials. There is no server geocoder service/provider interface in this version. Tests intercept search and tile requests, avoiding external network calls.

Map CSS/JS are served at `/_components/maps.css` and `/_components/maps.js`; use the existing Panel assets or `ComponentAssets.Scripts()` for standalone usage. CSP must allow your tile host under `img-src`, `data:` marker icons, and your geocoder under `connect-src`. Build bundled assets with `npm ci && npm run build` in `src/DotBlaze.UI`.

<a name="map-sample"></a>
### Sample and tests

Run migrations for SampleApp, then open `/admin/maps` (**Showcase → Maps**) as a verified user. The resource demonstrates all six components and stores records scoped to their owner.

```shell
dotnet test tests/DotBlaze.Tests --filter FullyQualifiedName~MapsTest
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~PanelMapsTest
npm --prefix tests/Browser run test:maps
```

## Common field API

These methods exist on every field (`Field<TSelf>`):

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/forms-create-dark.png">
  <img src="images/panel/forms-create.png" alt="The form showcase create page with every field type">
</picture>

```csharp
TextInput.Make("Name")
    .Label("Full name")                       // default label: "FullName" -> "Full Name"
    .HiddenLabel()                            // or .InlineLabel()
    .Placeholder("Jane Doe")
    .HelperText("Shown under the field.")
    .Hint("Optional").HintIcon("o-information-circle", "Tooltip text").HintColor("warning")
    .Prefix("https://").Suffix(".com")        // or .PrefixIcon("o-globe-alt") / .SuffixIcon(...)
    .Default("Jane")
    .Required().Disabled().ReadOnly()
    .Autofocus()
    .Visible(state => state["Type"] == "person")   // or .Hidden(state => ...), .Visible(bool)
    .Live()                                   // re-render on change; .Live(onBlur: true); .Live(debounce: 500)
    .AfterStateUpdated((state, value) => state["Slug"] = value.ToLowerInvariant())
    .Dehydrated(false)                        // validated, but not saved to the model
    .ExtraInputAttributes(new Dictionary<string, string> { ["data-test"] = "name" });
```

`ExtraInputAttributes` does not accept event handler (`on*`) or `live:` attributes.

## Validation

Define the rules on the same fields used by create and edit pages. [Read the validation guide](panel-forms-validation.md).

## Text input

Use a single-line input for a string, email address or scalar number. Choose the input type to match the value you expect. [Read the text input guide](panel-forms-text-input.md).

## Textarea

Use a textarea for multiline plain text. `Rows` sets its initial height, `Autosize` grows it with the content, and `MaxLength` bounds the value. [Read the textarea guide](panel-forms-textarea.md).

## Hidden

Keep a value in form state without rendering a visible control. Set security-sensitive defaults, such as record ownership, on the server. [Read the hidden guide](panel-forms-hidden.md).

## Select

Offer a controlled set of options. Option keys are submitted as values and the labels are shown to the reader. [Read the select guide](panel-forms-select.md).

## Checkbox and toggle

```csharp
Checkbox.Make("Terms").Accepted();
Toggle.Make("IsActive").OnColor("success").OffColor("danger").OnIcon("m-check").OffIcon("m-x-mark");
```

## Checkbox list

Let the reader choose several options at once. Give each option a stable key and use the same keys for descriptions. [Read the checkbox list guide](panel-forms-checkbox-list.md).

## Radio

Display all choices when the reader must pick one value. A description can explain the difference between plans. [Read the radio guide](panel-forms-radio.md).

## Toggle buttons

Present a short set of choices as adjacent buttons. Use `Multiple()` for a field that accepts several values. [Read the toggle buttons guide](panel-forms-toggle-buttons.md).

## Date, date-time and time pickers

Choose a date, time or combined timestamp. Configure display formatting separately from the stored value. [Read the date-time picker guide](panel-forms-date-time-picker.md).

## File upload

Choose a storage disk and directory, then restrict the type and size of accepted files. `MaxSize` is measured in kilobytes. [Read the file upload guide](panel-forms-file-upload.md).

## Rich editor

Offer rich text controls when the stored value is HTML. Choose toolbar buttons to match the formatting your application renders. [Read the rich editor guide](panel-forms-rich-editor.md).

## Markdown editor

Let authors write Markdown and inspect a preview before saving. [Read the markdown editor guide](panel-forms-markdown-editor.md).

## Code editor

Use a code editor for multiline source text. Set the language to communicate the expected syntax. Validate any structured value before consuming it. [Read the code editor guide](panel-forms-code-editor.md).

## Tags input

Accept a list of short strings. Suggestions speed up common entries and split keys determine when a tag is added. [Read the tags input guide](panel-forms-tags-input.md).

## Key-value

Edit a dictionary of named properties. You can restrict changes to keys when the application defines the allowed structure. [Read the key-value guide](panel-forms-key-value.md).

## Color picker

Use a color picker for a stored CSS color. Choose the format your application expects to read back. [Read the color picker guide](panel-forms-color-picker.md).

## Slider

Set the numeric range and step to define selectable positions. A dual slider stores both endpoints. [Read the slider guide](panel-forms-slider.md).

## Repeater

Use repeated rows for a collection with one shared schema, such as links with a label and URL. [Read the repeater guide](panel-forms-repeater.md).

## Builder

Give authors a choice of block types when items in a collection have different fields. [Read the builder guide](panel-forms-builder.md).

## Fields in action modals

An action's schema uses the same fields, including their validation:

```csharp
Action.Make("schedule").Schema(
    DatePicker.Make("Date").Required().AfterOrEqual("today"),
    Select.Make("Channel").Options(channels).Required(),
    TagsInput.Make("Labels"))
  .Handle(async (record, data) => { /* data["Date"], data["Labels"] (JSON) */ });
```

## Custom fields

Define a reusable field when an application-specific control needs its own value conversion, validation and Blade markup. [Read the custom fields guide](panel-forms-custom-fields.md).

## Styling

Field markup uses Filament class names (`fi-input-wrp`, `fi-fo-field`, `fi-fo-repeater-item`, and so on). The styles are in `assets/css/30-forms.css`, with dark variants under `:where(.dark)`. Scripted fields are set up by `assets/js/30-forms.js`. Panel bundles the calendar, editor and combobox libraries. See [registering assets](panel-advanced-registering-assets.md) for script entry points.

## Tests

```sh
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~PanelForms
node tests/Browser/panel.forms.e2e.js   # BASE_URL and SERVER_LOG as for panel.e2e.js
```
