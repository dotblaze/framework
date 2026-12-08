using DotBlaze.Schemas;
using DotBlaze.Actions;
using DotBlaze.Forms.Components;
using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Schemas.Components;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using SampleApp.Models;

namespace SampleApp.Panel.Resources.Showcase.Forms;
using Schema = DotBlaze.Schemas.Schema;

/// <summary>Every form field kind in one resource, grouped in sections (see docs/panel-forms.md).</summary>
public sealed class FormShowcaseResource : DotBlaze.Panel.Resources.Resource<FormShowcase>
{
    public override string Label => "Form showcase";
    public override string Slug => "form-showcase";
    public override string NavigationGroup => "Showcase";
    public override Query<FormShowcase> GetQuery() => FormShowcase.Where(r => r.UserId == (long)Auth.Id()!);
    protected override FormShowcase NewModel() => new() { UserId = (long)Auth.Id()! };
    public override Task<bool> CanView() => Task.FromResult(Auth.User<User>()?.EmailVerifiedAt is not null);
    public override Task<bool> CanCreate() => CanView();
    protected override async Task<bool> CanViewRecord(FormShowcase record) => await CanView() && record.UserId == (long)Auth.Id()!;
    protected override Task<bool> CanEdit(FormShowcase record) => CanViewRecord(record);
    protected override Task<bool> CanDelete(FormShowcase record) => CanViewRecord(record);
    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration>
    {
        ["index"] = Page.Route<ListFormShowcases>("/"),
        ["create"] = Page.Route<CreateFormShowcase>("/create"),
        ["edit"] = Page.Route<EditFormShowcase>("/{record}/edit")
    };

    public static readonly Dictionary<string, string> Categories = new() { ["hardware"] = "Hardware", ["software"] = "Software", ["service"] = "Service" };
    public static readonly Dictionary<string, string> Technologies = new() { ["dotnet"] = ".NET", ["laravel"] = "Laravel", ["react"] = "React", ["vue"] = "Vue", ["tailwind"] = "Tailwind CSS" };

    public override Schema Form(Schema schema) => schema.Columns(2).Components(
        Section.Make("Text inputs").Description("TextInput variants, affixes, masks and validation rules.").Columns(2).Schema(
            TextInput.Make("Name").Required().MaxLength(100).Unique<FormShowcase>(ignoreRecord: true).Hint("Unique").HintIcon("o-information-circle", "Names are unique across all records."),
            TextInput.Make("Email").Email().PrefixIcon("o-envelope").Placeholder("you@example.com"),
            TextInput.Make("Website").Url().Prefix("https://").SuffixIcon("o-globe-alt"),
            TextInput.Make("Phone").Tel().Mask("(999) 999-9999").Placeholder("(555) 123-4567"),
            TextInput.Make("Sku").Label("SKU").Regex("^[A-Z]{3}-[0-9]{3}$").Placeholder("ABC-123").HelperText("Three capitals, a dash and three digits.")
                .ValidationMessages(new Dictionary<string, string> { ["regex"] = "Use the ABC-123 format for :attribute." }),
            TextInput.Make("Price").Numeric().Prefix("$").MinValue(0).MaxValue(100000).Step(0.01m),
            TextInput.Make("Quantity").Integer().Suffix("pcs").MinValue(0).RequiredWith("Price"),
            TextInput.Make("Password").Password().Revealable().MinLength(8).Confirmed().Dehydrated(false).HelperText("Not saved: shows confirmed() and dehydrated(false)."),
            TextInput.Make("PasswordConfirmation").Label("Confirm password").Password().Revealable().Dehydrated(false),
            TextInput.Make("Reference").ReadOnly().Default("REF-0001").Datalist("REF-0001", "REF-0002"),
            Textarea.Make("Description").Autosize().Rows(3).MaxLength(2000).ColumnSpanFull(),
            Hidden.Make("Source").Default("showcase").Dehydrated(false)
        ),
        Section.Make("Choices").Columns(2).Schema(
            Select.Make("Category").Options(Categories).Required().Live(),
            Select.Make("Technologies").Multiple().Options(() => Technologies).MaxItems(3).HelperText("Multiple, searchable, at most three."),
            Select.Make("Country").Searchable().Options(new Dictionary<string, string> { ["id"] = "Indonesia", ["nl"] = "Netherlands", ["us"] = "United States", ["jp"] = "Japan", ["br"] = "Brazil" })
                .RequiredIf("Category", "service").DisablePlaceholderSelection(),
            Radio.Make("Plan").Options(new Dictionary<string, string> { ["free"] = "Free", ["pro"] = "Pro", ["enterprise"] = "Enterprise" })
                .Descriptions(new Dictionary<string, string> { ["free"] = "For side projects.", ["pro"] = "For growing teams.", ["enterprise"] = "Custom contracts." }),
            Checkbox.Make("IsFeatured").Label("Featured"),
            Toggle.Make("IsActive").Label("Active").OnColor("success").OffColor("danger").OnIcon("m-check").OffIcon("m-x-mark"),
            CheckboxList.Make("Features").Options(new Dictionary<string, string> { ["api"] = "API access", ["sso"] = "Single sign-on", ["audit"] = "Audit log", ["export"] = "Exports", ["webhooks"] = "Webhooks", ["support"] = "Priority support" })
                .Columns(3).Searchable().BulkToggleable().ColumnSpanFull(),
            ToggleButtons.Make("Status").Options(new Dictionary<string, string> { ["draft"] = "Draft", ["review"] = "In review", ["published"] = "Published" })
                .Colors(new Dictionary<string, string> { ["draft"] = "gray", ["review"] = "warning", ["published"] = "success" })
                .Icons(new Dictionary<string, string> { ["draft"] = "o-pencil", ["review"] = "o-eye", ["published"] = "o-check-circle" }).Grouped(),
            ToggleButtons.Make("Channels").Multiple().Inline().Options(new Dictionary<string, string> { ["web"] = "Web", ["mobile"] = "Mobile", ["email"] = "Email" })
        ),
        Section.Make("Dates").Columns(3).Schema(
            DatePicker.Make("ReleaseDate").MinDate("2020-01-01").MaxDate("2035-12-31"),
            DateTimePicker.Make("PublishAt").Native(false).Seconds(false).DisplayFormat("d M Y H:i").After("ReleaseDate"),
            TimePicker.Make("OpensAt").Seconds(false)
        ),
        Section.Make("Rich content").Schema(
            RichEditor.Make("Content").ToolbarButtons("bold", "italic", "underline", "strike", "link", "h2", "h3", "blockquote", "bulletList", "orderedList", "undo", "redo"),
            MarkdownEditor.Make("Notes"),
            CodeEditor.Make("Snippet").Language(CodeEditorLanguage.Json)
        ),
        Section.Make("Collections").Columns(2).Schema(
            TagsInput.Make("Tags").Suggestions("alpha", "beta", "stable").SplitKeys(",", "Tab").MaxItems(10),
            TagsInput.Make("Keywords").Separator(",").Color("success"),
            KeyValue.Make("Meta").KeyLabel("Property").ValueLabel("Value").Reorderable().ColumnSpanFull(),
            Repeater.Make("Links").Schema(TextInput.Make("Label").Required().MaxLength(100), TextInput.Make("Url").Url().Required(), Toggle.Make("External"))
                .Columns(2).Collapsible().Cloneable().ItemLabel(row => row.GetValueOrDefault("Label")).AddActionLabel("Add link").MaxItems(5).ColumnSpanFull(),
            Builder.Make("Blocks").Blocks(
                Block.Make("heading").Icon("o-h1").Label(data => data.GetValueOrDefault("Content")).Schema(
                    TextInput.Make("Content").Required(), Select.Make("Level").Options(new Dictionary<string, string> { ["h2"] = "Heading 2", ["h3"] = "Heading 3" }).Default("h2")).Columns(2),
                Block.Make("paragraph").Icon("o-bars-3-bottom-left").Schema(Textarea.Make("Content").Required().Rows(3)),
                Block.Make("image").Icon("o-photo").Schema(TextInput.Make("Url").Url().Required(), TextInput.Make("Alt").Label("Alt text"))
            ).Cloneable().MaxItems(10).ColumnSpanFull()
        ),
        Section.Make("Uploads").Columns(2).Schema(
            FileUpload.Make("Cover").Image().ImageEditor().ImageEditorAspectRatioOptions(null, "16:9", "4:3", "1:1")
                .Disk("public").Directory("showcase").MaxSize(2048).Openable().Downloadable(),
            FileUpload.Make("Attachments").Multiple().Reorderable().Disk("public").Directory("showcase").MaxFiles(5).MaxSize(4096)
                .AcceptedFileTypes("image/png", "image/jpeg", "application/pdf", "text/plain")
        ),
        Section.Make("More").Columns(2).Schema(
            ColorPicker.Make("Color").Hint("hex"),
            ColorPicker.Make("Accent").Rgb().Hint("rgb()"),
            Slider.Make("Rating").Range(0, 10).Step(1).Tooltips().Pips(),
            Slider.Make("PriceRange").Label("Price range").Range(0, 1000).Step(50).Dual().Tooltips(),
            StarRating.Make("Stars").Stars(5).HelperText("A custom Field<T> with its own view.")
        )
    );

    public override Table<FormShowcase> Table(Table<FormShowcase> table) => table
        .Columns(TextColumn.Make("Name").Searchable().Sortable(), TextColumn.Make("Category"), TextColumn.Make("Status"), TextColumn.Make("UpdatedAt").Label("Updated").DateTime())
        .RecordActions(EditAction.Make(),
            DotBlaze.Actions.Action.Make("schedule").Label("Schedule")
                .Authorize(record => Task.FromResult(record is FormShowcase showcase && showcase.UserId == (long)Auth.Id()!)).Schema(
                DatePicker.Make("Date").Required().AfterOrEqual("today"),
                Select.Make("Channel").Options(new Dictionary<string, string> { ["web"] = "Web", ["email"] = "Email" }).Required(),
                Toggle.Make("Notify").Default(true),
                TagsInput.Make("Labels"))
            .Handle(async (record, data) =>
            {
                var showcase = (FormShowcase)record!;
                showcase.PublishAt = DateTime.Parse(data["Date"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal);
                showcase.Channels = System.Text.Json.JsonSerializer.Serialize(new[] { data["Channel"] });
                await showcase.Save();
            }),
            DeleteAction.Make());
}

public sealed class ListFormShowcases : ListRecords<FormShowcaseResource>;
public sealed class CreateFormShowcase : CreateRecord<FormShowcaseResource>;
public sealed class EditFormShowcase : EditRecord<FormShowcaseResource>;
