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

Rules run on the server when the form is saved. A live field also checks its sync rules each time it updates. `Required` runs first, and the other rules are skipped when the value is empty.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/forms-validation-dark.png">
  <img src="images/panel/forms-validation.png" alt="Inline validation errors and the error banner">
</picture>

```csharp
TextInput.Make("Email").Email().Required().Unique<User>(ignoreRecord: true);
TextInput.Make("Website").Url();
TextInput.Make("Sku").Regex("^[A-Z]{3}-[0-9]{3}$");
TextInput.Make("Handle").AlphaDash().MinLength(3).MaxLength(30);   // or .Length(8)
TextInput.Make("Price").Numeric().MinValue(0).MaxValue(1000);
TextInput.Make("Age").Integer();
Select.Make("Size").In("s", "m", "l");                              // .NotIn(...)
TextInput.Make("Password").Password().Confirmed();                  // compares PasswordConfirmation
TextInput.Make("Repeat").Same("Password");                          // .Different("OldPassword")
TextInput.Make("Company").RequiredIf("Type", "business");           // RequiredUnless, RequiredWith, RequiredWithout
DatePicker.Make("EndsOn").After("StartsOn");                        // Before, BeforeOrEqual, AfterOrEqual; "today", "tomorrow", "now", "2026-01-31"
Select.Make("AuthorId").Exists<User>("id");
```

`Unique<TModel>(column, ignoreRecord)` and `Exists<TModel>(column)` query the database. They run asynchronously when the form is saved or a modal action is confirmed. When `ignoreRecord` is true, the edit page ignores the record that is being edited.

Custom rules and messages:

```csharp
TextInput.Make("Code")
    .Rule((value, state) => int.TryParse(value, out var n) && n % 2 == 0 ? null : "The code must be even.")
    .Rule(async (value, state) => await Codes.IsFree(value) ? null : "That code is taken.")   // async: runs on save
    .ValidationMessages(new Dictionary<string, string> { ["required"] = "We need a :attribute.", ["regex"] = "Use ABC-123." })
    .ValidationAttribute("product code");
```

Messages are keyed by rule name (`required`, `email`, `regex`, `unique`, `min`, `max`, ...). `:attribute` is replaced with the validation attribute, which defaults to the label.

## Text input

```csharp
TextInput.Make("Email").Email();
TextInput.Make("Password").Password().Revealable();
TextInput.Make("Phone").Tel().Mask("(999) 999-9999");   // 9 = digit, a = letter, * = any
TextInput.Make("Website").Url();
TextInput.Make("Price").Numeric().Step(0.01m);
TextInput.Make("Quantity").Integer();
TextInput.Make("Country").Datalist("Indonesia", "Netherlands");
TextInput.Make("Code").Autocomplete("one-time-code").InputMode("numeric");
```

## Textarea

```csharp
Textarea.Make("Description").Rows(4).Autosize().MaxLength(2000);
```

## Hidden

```csharp
Hidden.Make("Source").Default("import");
```

## Select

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

## Checkbox and toggle

```csharp
Checkbox.Make("Terms").Accepted();
Toggle.Make("IsActive").OnColor("success").OffColor("danger").OnIcon("m-check").OffIcon("m-x-mark");
```

## Checkbox list

```csharp
CheckboxList.Make("Features")
    .Options(features).Descriptions(descriptions)
    .Columns(3).Searchable().BulkToggleable().MinItems(1);
```

## Radio

```csharp
Radio.Make("Plan").Options(plans).Descriptions(descriptions).Inline();
Radio.Make("Confirmed").Boolean();     // Yes / No
```

## Toggle buttons

```csharp
ToggleButtons.Make("Status").Options(statuses)
    .Colors(new Dictionary<string, string> { ["draft"] = "gray", ["published"] = "success" })
    .Icons(new Dictionary<string, string> { ["draft"] = "o-pencil", ["published"] = "o-check-circle" })
    .Grouped();
ToggleButtons.Make("Channels").Multiple().Inline().Options(channels);
```

## Date, date-time and time pickers

```csharp
DatePicker.Make("ReleaseDate").MinDate("2020-01-01").MaxDate("2035-12-31");
DateTimePicker.Make("PublishAt").Native(false).Seconds(false).DisplayFormat("d M Y H:i").FirstDayOfWeek(1);
TimePicker.Make("OpensAt").Seconds(false);
DatePicker.Make("Day").Native(false).DisabledDates("2026-12-25", "2026-12-26");
```

Pickers use the browser's native input by default. `Native(false)` opens a calendar (flatpickr), and `DisplayFormat` uses flatpickr tokens. The stored value is always ISO (`2026-05-02`, `2026-05-02T09:30`, `09:30`). It can be converted to `DateTime`, `DateOnly`, `TimeOnly`, `TimeSpan` or `DateTimeOffset`.

## File upload

```csharp
FileUpload.Make("Cover").Image().Disk("public").Directory("covers").MaxSize(2048).Downloadable();
FileUpload.Make("Attachments").Multiple().Reorderable().MaxFiles(5).AcceptedFileTypes("application/pdf", "image/png");
```

## Rich editor

```csharp
RichEditor.Make("Content")
    .ToolbarButtons("bold", "italic", "underline", "strike", "link", "h2", "h3", "blockquote", "bulletList", "orderedList", "codeBlock", "undo", "redo");
RichEditor.Make("Summary").DisableToolbarButtons("link");
```

The editor stores HTML. `HtmlSanitizer.Sanitize` keeps only formatting tags and safe links. `script` and `style` elements are removed along with their content, and so are event attributes and `javascript:` URLs. Render the stored HTML only after it has been sanitized.

## Markdown editor

```csharp
MarkdownEditor.Make("Notes");
```

The editor has a toolbar and Write and Preview tabs. It stores Markdown text.

## Code editor

```csharp
CodeEditor.Make("Snippet").Language("JSON");
```

## Tags input

```csharp
TagsInput.Make("Tags").Suggestions("alpha", "beta").SplitKeys(",", "Tab").MaxItems(10).Reorderable();
TagsInput.Make("Keywords").Separator(",").Color("success");   // stored as "a,b" instead of JSON
```

## Key-value

```csharp
KeyValue.Make("Meta").KeyLabel("Property").ValueLabel("Value").AddActionLabel("Add property").Reorderable();
KeyValue.Make("Headers").EditableKeys(false).Addable(false).Deletable(false);
```

A key-value field stores a JSON object.

## Color picker

```csharp
ColorPicker.Make("Color");          // #rrggbb
ColorPicker.Make("Accent").Rgb();   // or .Rgba(), .Hsl()
```

## Slider

```csharp
Slider.Make("Rating").Range(0, 10).Step(1).Tooltips().Pips();
Slider.Make("PriceRange").Range(0, 1000).Step(50).Dual();   // stored as ["200","800"]
```

## Repeater

```csharp
Repeater.Make("Links")
    .Schema(TextInput.Make("Label").Required(), TextInput.Make("Url").Url().Required(), Toggle.Make("External"))
    .Columns(2).Collapsible().Cloneable().Reorderable()
    .ItemLabel(row => row.GetValueOrDefault("Label"))
    .AddActionLabel("Add link").MinItems(1).MaxItems(5);
```

Rows are saved as a JSON array of objects. Fields inside an item are validated per row, and errors show under the field in that row.

## Builder

A builder is a repeater whose items each use one of several block schemas.

```csharp
Builder.Make("Content").Blocks(
    Block.Make("heading").Icon("o-h1").Label(data => data.GetValueOrDefault("Content"))
        .Schema(TextInput.Make("Content").Required(), Select.Make("Level").Options(levels)).Columns(2),
    Block.Make("paragraph").Icon("o-bars-3-bottom-left").Schema(Textarea.Make("Content").Required()),
    Block.Make("image").Schema(TextInput.Make("Url").Url().Required()).MaxItems(3)
).Cloneable().Collapsed().BlockNumbers().MaxItems(10);
```

Builder state is stored as `[{"type":"heading","data":{"Content":"Intro","Level":"h2"}}]`. Unknown block types are rejected, and so are blocks beyond their `MaxItems`.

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

Subclass `Field<TSelf>`, set the field's options and validation, and point it at a Razor view:

```csharp
public sealed class StarRating : Field<StarRating>
{
    StarRating(string name) : base(name) { InputType = "star-rating"; DefaultValue = "0"; }
    public static StarRating Make(string name) => new StarRating(name).View("/app/Panel/Fields/StarRating.cshtml");
    public int StarCount { get; private set; } = 5;
    public StarRating Stars(int count) { StarCount = count; return this; }
    public override Type ItemValueType => typeof(int);
    protected override string? ValidateValue(string value, IReadOnlyDictionary<string, string> state) =>
        int.TryParse(value, out var stars) && stars >= 0 && stars <= StarCount ? null : Message("stars", $"Choose up to {StarCount} stars.");
}
```

```cshtml
@model DotBlaze.Panel.ComponentView
@using DotBlaze.Panel
@{ var field = (StarRating)Model.Component; }
@PanelFields.FieldStart(Model, labelFor: false)
<div role="radiogroup" aria-labelledby="@(Model.Id)-label">
    @for (var star = 1; star <= field.StarCount; star++)
    {
        var id = Model.Id + "-" + star;
        @PanelFields.Control(Model, "input").Attr("id", id).Attr("type", "radio").Attr("value", star).Attr("checked", Model.Value == star.ToString())
        <label for="@id">&#9733;</label>
    }
</div>
@PanelFields.FieldEnd(Model)
```

`PanelFields.Control` builds an input that already has the field's `id`, `name`, `live:model` binding, `required`, `disabled` and ARIA attributes. `FieldStart` and `FieldEnd` render the label, hint, helper text and error. If you don't call `.View(...)`, the panel looks for `/Views/Panel/Components/{ClassName}.cshtml`.

To convert values, override `ReadValue` (model to state), `ConvertValue` (state to model) and `IsEmpty`. A field that keeps a list or an object in state can use `FieldState.ToList`/`FromList` and `ToObject`/`FromObject`.

## Styling

Field markup uses Filament class names (`fi-input-wrp`, `fi-fo-field`, `fi-fo-repeater-item`, and so on). The styles are in `assets/css/30-forms.css`, with dark variants under `:where(.dark)`. Scripted fields are set up by `assets/js/30-forms.js`. It loads the calendar, editor and combobox scripts only when a page needs them.

## Tests

```sh
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~PanelForms
node tests/Browser/panel.forms.e2e.js   # BASE_URL and SERVER_LOG as for panel.e2e.js
```
