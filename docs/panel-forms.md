# Panel forms

Panel forms are built from fields in `DotBlaze.Forms.Components`. Each field has a fluent API in the Filament style: `TextInput.Make("Name").Required().MaxLength(100)`. A field works the same way on create and edit pages, in action modals, and inside repeater and builder items. The **Form showcase** resource in the sample app (`samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs`) uses every field on this page.

```csharp
public override Schema Form(Schema schema) => schema.Columns(2).Components(
    TextInput.Make("Title").Required().MaxLength(200),
    Select.Make("Status").Options(new Dictionary<string, string> { ["draft"] = "Draft", ["published"] = "Published" }).Required(),
    RichEditor.Make("Body").ColumnSpanFull());
```

Form state is a set of strings, so each field converts its value. Lists and objects such as tags, key-value pairs, multiple selects, repeaters and builders are stored as JSON. Dates are stored in ISO format. Rich editor HTML is sanitized when it is read and again when it is saved.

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
