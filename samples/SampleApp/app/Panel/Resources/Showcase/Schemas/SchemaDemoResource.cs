using DotBlaze.Actions;
using DotBlaze.Forms.Components;
using DotBlaze.Infolists.Components;
using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Schemas.Components;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using SampleApp.Models;

namespace SampleApp.Panel.Resources.Showcase.Schemas;
using Schema = DotBlaze.Schemas.Schema;
using Component = DotBlaze.Schemas.Component;
using DotBlaze.Schemas;

/// <summary>Showcase of schema layouts (sections, tabs, grid, flex, fieldset, callout, prime components) and every infolist entry.</summary>
public sealed class SchemaDemoResource : DotBlaze.Panel.Resources.Resource<SchemaDemo>
{
    public override string Label => "Schema demos";
    public override string NavigationGroup => "Showcase";
    public override Schema Form(Schema schema) => schema.Components(SchemaDemoSchemas.Fields(wizard: false));
    public override Schema Infolist(Schema schema) => SchemaDemoSchemas.Infolist(schema);
    public override Table<SchemaDemo> Table(Table<SchemaDemo> table) => SchemaDemoSchemas.Table(table);
    public override Query<SchemaDemo> GetQuery() => SchemaDemo.Where(demo => demo.UserId == (long)Auth.Id()!);
    protected override SchemaDemo NewModel() => new() { UserId = (long)Auth.Id()! };
    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration>
    {
        ["index"] = Page.Route<ListSchemaDemos>("/"),
        ["create"] = Page.Route<CreateSchemaDemo>("/create"),
        ["view"] = Page.Route<ViewSchemaDemo>("/{record}"),
        ["edit"] = Page.Route<EditSchemaDemo>("/{record}/edit")
    };
}

/// <summary>The same record created with a wizard: Next validates each step on the server.</summary>
public sealed class SchemaWizardResource : DotBlaze.Panel.Resources.Resource<SchemaDemo>
{
    public override string Slug => "schema-wizards";
    public override string Label => "Wizard demos";
    public override string NavigationGroup => "Showcase";
    public override Schema Form(Schema schema) => schema.Components(SchemaDemoSchemas.Fields(wizard: true));
    public override Schema Infolist(Schema schema) => SchemaDemoSchemas.Infolist(schema);
    public override Table<SchemaDemo> Table(Table<SchemaDemo> table) => SchemaDemoSchemas.Table(table);
    public override Query<SchemaDemo> GetQuery() => SchemaDemo.Where(demo => demo.UserId == (long)Auth.Id()!);
    protected override SchemaDemo NewModel() => new() { UserId = (long)Auth.Id()! };
    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration>
    {
        ["index"] = Page.Route<ListSchemaWizards>("/"),
        ["create"] = Page.Route<CreateSchemaWizard>("/create"),
        ["view"] = Page.Route<ViewSchemaWizard>("/{record}"),
        ["edit"] = Page.Route<EditSchemaWizard>("/{record}/edit")
    };
}

public sealed class ListSchemaDemos : ListRecords<SchemaDemoResource>;
public sealed class CreateSchemaDemo : CreateRecord<SchemaDemoResource>;
public sealed class EditSchemaDemo : EditRecord<SchemaDemoResource>;
public sealed class ViewSchemaDemo : ViewRecord<SchemaDemoResource>;
public sealed class ListSchemaWizards : ListRecords<SchemaWizardResource>;
public sealed class CreateSchemaWizard : CreateRecord<SchemaWizardResource>;
public sealed class EditSchemaWizard : EditRecord<SchemaWizardResource>;
public sealed class ViewSchemaWizard : ViewRecord<SchemaWizardResource>;

public static class SchemaDemoSchemas
{
    static readonly Dictionary<string, string> Statuses = new() { ["draft"] = "Draft", ["reviewing"] = "Reviewing", ["published"] = "Published" };
    static string? Json(string value, char start) => value.Length == 0 || (value.TrimStart().StartsWith(start) && IsJson(value)) ? null : "Enter valid JSON.";
    static bool IsJson(string value) { try { System.Text.Json.JsonDocument.Parse(value).Dispose(); return true; } catch (System.Text.Json.JsonException) { return false; } }

    static Component[] Profile() =>
    [
        TextInput.Make("Name").Required().MaxLength(255),
        TextInput.Make("Email").Email().Required().MaxLength(255),
        TextInput.Make("Website").MaxLength(255).Placeholder("https://example.com"),
        TextInput.Make("AvatarUrl").Label("Avatar URL").MaxLength(500),
    ];
    static Component[] Pricing() =>
    [
        Flex.Make(
            TextInput.Make("Price").Numeric().MinValue(0).Required(),
            Toggle.Make("IsFeatured").Label("Featured").Grow(false)
        ).VerticallyAlignCenter(),
        Select.Make("Status").Options(Statuses).Required().Default("draft"),
        DateTimePicker.Make("LaunchedAt").Label("Launched at"),
    ];
    static Component[] Details() =>
    [
        Textarea.Make("Bio").Rows(4).MaxLength(5000).HelperText("Markdown is supported on the view page."),
        TextInput.Make("Tags").MaxLength(500).HelperText("Comma separated."),
        TextInput.Make("Color").MaxLength(32),
        Fieldset.Make("JSON").Schema(
            Textarea.Make("Settings").Rows(4).Rule((v, _) => Json(v, '{')),
            Textarea.Make("Payload").Rows(4).Rule((v, _) => Json(v, '{')),
            Textarea.Make("Milestones").Rows(4).Rule((v, _) => Json(v, '[')).ColumnSpanFull()
                .HelperText("An array of objects with Title, Date and Done.")
        ),
    ];

    public static Component[] Fields(bool wizard) => wizard
        ?
        [
            Wizard.Make(
                Step.Make("Profile").Description("Who it is").Icon("heroicon-o-user").Schema(Profile()).Columns(2),
                Step.Make("Pricing").Description("What it costs").Icon("heroicon-o-currency-dollar").Schema(Pricing()),
                Step.Make("Details").Description("Everything else").Icon("heroicon-o-document-text").Schema(Details())
            ).SubmitAction("Create demo").Key("demo")
        ]
        :
        [
            Callout.Make("Everything on this page is a schema component").Description("Sections, tabs, grids, flex rows and fieldsets lay out the fields; callouts and text are prime components.").Info(),
            Section.Make("Profile").Description("The basics, in a section with an icon and a header slot.").Icon("heroicon-o-user")
                .HeaderActions(Text.Make("Required").Badge().Color("warning"))
                .Schema(Profile()).Columns(new { @default = 1, md = 2 }),
            Tabs.Make("Options",
                Tab.Make("Pricing").Icon("heroicon-o-currency-dollar").Schema(Pricing()),
                Tab.Make("Details").Icon("heroicon-o-document-text").Badge("JSON", "info").Schema(Details()),
                Tab.Make("About").Schema(
                    Text.Make("Prime components").Size("md").Weight("semibold"),
                    UnorderedList.Make("Text with color, size, weight and badges", "Icons and images", "Sanitized rich content"),
                    RichContent.Make("<p>This is <strong>sanitized</strong> HTML.<script>alert(1)</script></p>")
                )
            ).PersistTabInQueryString(),
            Section.Make("Advanced").Description("Collapsed by default.").Collapsed().Compact().Schema(
                Grid.Make(new { @default = 1, md = 3 }).Schema(
                    Text.Make("Grid cell 1"), Text.Make("Grid cell 2").Color("primary"), Text.Make("Copy me").Copyable().FontFamily("mono")
                )
            ),
        ];

    public static Schema Infolist(Schema schema) => schema.Components(
        Section.Make("Profile").Description("Text entries with icons, links, copy buttons and hints.").Icon("heroicon-o-user").Aside().Schema(
            TextEntry.Make("Name").Weight("semibold").Size("md").Hint("Display name").HintIcon("heroicon-m-information-circle", "Shown on cards"),
            TextEntry.Make("Email").Icon("heroicon-m-envelope").Copyable(message: "Email copied"),
            TextEntry.Make("Website").Url(record => ((SchemaDemo)record).Website, openInNewTab: true).Placeholder("No website"),
            ImageEntry.Make("AvatarUrl").Label("Avatar").Circular().ImageSize("4rem").Placeholder("No avatar"),
            ProgressEntry.Make("Price").Label("Budget used").Maximum(1000)
        ).Columns(2),
        Tabs.Make("Record",
            Tab.Make("Overview").Icon("heroicon-o-eye").Schema(
                TextEntry.Make("Status").Badge().Color(state => state switch { "published" => "success", "reviewing" => "warning", _ => "gray" })
                    .FormatStateUsing(state => Statuses.GetValueOrDefault(state?.ToString() ?? "", state?.ToString() ?? "")),
                IconEntry.Make("IsFeatured").Label("Featured").Boolean(),
                TextEntry.Make("Price").Money("usd"),
                TextEntry.Make("LaunchedAt").Label("Launched").DateTime().Placeholder("Not launched"),
                TextEntry.Make("CreatedAt").Label("Created").Since(),
                ColorEntry.Make("Color").Copyable(),
                TextEntry.Make("Tags").Badge().Separator(",").Color("info").LimitList(4, expandable: true),
                RatingStars.Make().Label("Rating").ColumnSpanFull()
            ).Columns(new { @default = 1, md = 2, xl = 3 }),
            Tab.Make("Content").Icon("heroicon-o-document-text").Schema(
                TextEntry.Make("Bio").Markdown().Placeholder("No bio").ColumnSpanFull(),
                TextEntry.Make("Tags").Label("Tags (bulleted)").Separator(",").Bulleted()
            ),
            Tab.Make("Data").Icon("heroicon-o-code-bracket").Badge("3").Schema(
                KeyValueEntry.Make("Settings").KeyLabel("Setting"),
                CodeEntry.Make("Payload").Language("json").Copyable(),
                RepeatableEntry.Make("Milestones").Schema(
                    TextEntry.Make("Title").Weight("medium"),
                    TextEntry.Make("Date").Date(),
                    IconEntry.Make("Done").Boolean()
                ).Columns(3).ColumnSpanFull(),
                RepeatableEntry.Make("Milestones").Label("Milestones (table)").Table().Schema(
                    TextEntry.Make("Title"), TextEntry.Make("Date").Date(), IconEntry.Make("Done").Boolean()
                ).ColumnSpanFull()
            ).Columns(2)
        ),
        Callout.Make("Featured record").Description("This record is shown on the home page.").Success().VisibleWhen(state => state.GetValueOrDefault("IsFeatured") == "true"),
        Section.Make("Empty state").Collapsible().Schema(
            EmptyState.Make("No invoices yet").Description("Invoices appear here once the record is billed.").Icon("heroicon-o-document").Contained(false)
        )
    );

    public static Table<SchemaDemo> Table(Table<SchemaDemo> table) => table
        .Columns(TextColumn.Make("Name").Searchable().Sortable(), TextColumn.Make("Status"), TextColumn.Make("CreatedAt").Label("Created").DateTime())
        .RecordActions(ViewAction.Make(), EditAction.Make(), DeleteAction.Make());
}

/// <summary>A custom schema component: a Component subclass with its own Razor view.</summary>
public sealed class RatingStars : DotBlaze.Schemas.Component
{
    public int Stars { get; private set; } = 4;
    RatingStars() { this.View("/resources/views/panel/rating-stars.cshtml"); }
    public static RatingStars Make(int stars = 4) => new() { Stars = Math.Clamp(stars, 0, 5) };
    public RatingStars Label(string label) { LabelText = label; return this; }
}

/// <summary>A custom infolist entry: an Entry subclass with its own view (a progress bar of the value against a maximum).</summary>
public sealed class ProgressEntry : Entry<ProgressEntry>
{
    ProgressEntry(string name) : base(name) { this.View("/resources/views/panel/progress-entry.cshtml"); }
    public decimal MaximumValue { get; private set; } = 100;
    public static ProgressEntry Make(string name) => new(name);
    public ProgressEntry Maximum(decimal maximum) { MaximumValue = maximum; return this; }
    public int Percent(object record) => State(record) is { } value && decimal.TryParse(DotBlaze.Support.PropertyPath.Format(value), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var number) && MaximumValue > 0
        ? (int)Math.Clamp(Math.Round(number / MaximumValue * 100), 0, 100) : 0;
}
