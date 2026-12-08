# DotBlaze.Panel

An optional admin framework using resource definitions, schemas, tables, actions, pages, and panel providers. Forms and tables run through DotBlaze Live; authentication, policies, model persistence, CSRF, and UI components come from the existing framework.

The architectural reference is [Filament's 4.x branch](https://github.com/filamentphp/filament/tree/819374ac7576ba02cbb05c3d4b51664f6e7ca455), pinned to commit `819374ac7576ba02cbb05c3d4b51664f6e7ca455`. This is a C# implementation of the resource-oriented structure and fluent configuration pattern, **not complete Filament feature parity or a PHP compatibility layer**. See the coverage section before choosing it for an application.

## Packages

Install `DotBlaze.Panel` to bring in its dependencies. Every module is packaged separately, under the repository's existing `src/` convention:

| Filament package | DotBlaze package | Current responsibility |
|---|---|---|
| panels | DotBlaze.Panel | Providers, routing, resources, pages, Live runtime, generators, compiled Razor views and assets |
| schemas | DotBlaze.Schemas | Component trees, columns, sections, visibility |
| forms | DotBlaze.Forms | Field definitions, state rules and validation |
| tables | DotBlaze.Tables | Columns, search, ordering, filters and pagination |
| actions | DotBlaze.Actions | Record actions, action forms, confirmations and bulk action definitions |
| infolists | DotBlaze.Infolists | Read-only text entries |
| widgets | DotBlaze.Widgets | Stats overview widgets |
| notifications | DotBlaze.Notifications | Flash feedback |
| support | DotBlaze.Support | Declared property paths and invariant scalar conversion |

The component packages provide definitions reusable by application code. The current renderer and Live integration belong to Panel; standalone form/table rendering outside Panel is not yet supplied. These source packages are not automatically published to NuGet.

## Install and generate

When the packages are available in your configured NuGet source:

```sh
dotnet add package DotBlaze.Panel
dotnet run -- make:panel Admin
dotnet run -- make:panel-resource Product --generate --view
```

The equivalent commands through the installed tool are `dotblaze make:panel Admin` and `dotblaze make:panel-resource Product --generate --view`.

The model must already exist and compile. `--generate` reads EF metadata without querying application records. It generates fields only for explicitly `[Fillable]` writable scalar properties, excluding primary keys, foreign keys, generated values, `[Hidden]`, and `[Guarded]` properties. Review the generated fields and configure trusted ownership separately. Without `--generate`, schema/table definitions are empty. `--view` adds a view page and infolist. Existing files are protected unless `--force` is passed; a conflict is detected before any file is written.

The generated structure follows the Filament 4 resource layout:

```text
app/
  Providers/Panel/AdminPanelProvider.cs
  Panel/Resources/Products/
    ProductResource.cs
    Schemas/
      ProductForm.cs
      ProductInfolist.cs
    Tables/
      ProductsTable.cs
    Pages/
      ListProducts.cs
      CreateProduct.cs
      EditProduct.cs
      ViewProduct.cs
```

Generated providers enable the panel login page and initially deny access. Configure the application's user model, choose the users who may enter, and define model policies before granting access.

An alternative item template is available:

```sh
dotnet new install DotBlaze.Templates
dotnet new dotblaze-panel -n YourAppNamespace -o app/Providers/Panel
```

This creates only `AdminPanelProvider.cs`. Use either the command or the item template for a given panel, not both.

## Panel provider

```csharp
using DotBlaze.Panel;

namespace Shop.Providers.Panel;

public sealed class AdminPanelProvider : PanelProvider
{
    public override DotBlaze.Panel.Panel Panel(DotBlaze.Panel.Panel panel) => panel
        .Id("admin")
        .Path("admin")
        .Login()
        .BrandName("Shop administration")
        .Access(_ => DotBlaze.Gate.Allows("viewPanel"))
        .DiscoverResources(typeof(AdminPanelProvider).Assembly, "Shop.Panel.Resources");
}
```

Define `viewPanel` in the application. Resource discovery is limited to the supplied assembly and namespace; it does not turn every model into a resource. Explicit registration is also available with `.Resources(typeof(ProductResource))`.

Register another provider with a unique `.Id()` and non-overlapping `.Path()` for a second panel. Each panel has its own access callback, resources, widgets and `.Middleware(...)`.

### Panel login

`.Login()` enables a branded sign-in page at the panel's path, such as `/admin/login`. Set `.LoginRouteSlug("sign-in")` to use `/admin/sign-in`. Panels without `.Login()` use the application's configured login URL. All panels share the application's user accounts and session.

The form supports email, password and remember me. The panel checks its access rule before signing in the user. Accounts with confirmed two-factor authentication complete a second step on the same page using an authenticator or recovery code. Successful sign-in returns to the requested panel URL, or the panel dashboard for direct visits. The default sign-out action posts to `/admin/logout` and returns to the panel login page.

For a custom Razor form, pass its view path to `.Login("/Views/Admin/SignIn.cshtml")`. The view receives a `PanelLoginView` with the panel, email, remember selection, error message and challenge state. Post to `Panel.LoginPath` with an antiforgery token. Use `email`, `password` and `remember` for sign-in, or `code` for the second factor.

### Multi-factor authentication

Enable both enrollment methods on the built-in profile page:

```csharp
panel.Login().Profile().MultiFactorAuthentication();
```

Use `MultiFactorAuthentication(required: true)` to require enrollment before accessing panel resources. Users who already have an application session must still satisfy the panel challenge. The setting applies to this panel; the application controls its own sign-in routes.

- For an authenticator app, implement `ITwoFactorAuthenticatable` on the user model and add the [two-factor columns](two-factor.md). Under **Profile ? Manage multi-factor authentication**, enter the current password, add the setup key to the authenticator and confirm a code. Save the eight recovery codes shown after confirmation. Regenerating them replaces the previous set.
- For email, implement `DotBlaze.Panel.IPanelEmailMfa` with an `Email` address and a persisted `bool PanelEmailMfaEnabled` property. Add a boolean `panel_email_mfa_enabled` column defaulting to false, and keep the property out of mass assignment. Confirm a code sent to the account address to enable it. During sign-in, select **Email me a code**. Email codes expire after five minutes and are bound to the panel, session and purpose.

Apply the migration before enabling MFA. Configure a working mail transport for email codes. Multi-instance deployments need shared session and cache storage with atomic add and lock support. The sample migration is `AddPanelEmailMfa`.


### Appearance

The panel ships its own stylesheet in the style of Filament: a collapsible sidebar with grouped navigation (a drawer on
phones), a topbar with the notifications bell and the user menu, breadcrumbs, tables in ring-bordered containers with
icon row actions, confirmation modals and toast notifications. The primary color is amber by default; change it with
`.PrimaryColor("#6366f1")` or a full set with `.Colors(new { primary = Color.Indigo, gray = Color.Zinc })`. Shades are
derived from any CSS color, and you can override the `--fi-primary` CSS variable instead. `.DarkMode()` adds a light,
dark and system theme switcher. Brand logo, favicon, font, content width, icon aliases, CSS hooks and render hooks are
described in [Panel shell](panel-shell.md#styling).

Page titles use the singular `ModelLabel` ("Create Post", "Edit Post"). It defaults to `Label` without a trailing
plural "s"; override it for irregular plurals (`public override string ModelLabel => "Category";`).

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/list-dark.png">
  <img src="images/panel/list.png" alt="Panel list page with search, filters, column manager, row actions and pagination">
</picture>

Named routes include the panel ID: `panel.admin.index`, `panel.admin.products.index`, and the keys returned by `GetPages()`. Use the generated paths or `PanelOptions.ResourceUrl` when creating links.

## Resource, form and table

```csharp
using DotBlaze.Panel.Resources;
using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Tables;
using Shop.Models;
using Shop.Panel.Resources.Products.Pages;
using Shop.Panel.Resources.Products.Schemas;
using Shop.Panel.Resources.Products.Tables;

namespace Shop.Panel.Resources.Products;
using Schema = DotBlaze.Schemas.Schema;

public sealed class ProductResource : Resource<Product>
{
    public override Schema Form(Schema schema) => ProductForm.Configure(schema);
    public override Table<Product> Table(Table<Product> table) => ProductsTable.Configure(table);
    public override Schema Infolist(Schema schema) => ProductInfolist.Configure(schema);

    public override IReadOnlyDictionary<string, PageRegistration> GetPages() =>
        new Dictionary<string, PageRegistration>
        {
            ["index"] = Page.Route<ListProducts>("/"),
            ["create"] = Page.Route<CreateProduct>("/create"),
            ["view"] = Page.Route<ViewProduct>("/{record}"),
            ["edit"] = Page.Route<EditProduct>("/{record}/edit")
        };
}
```

Schema configuration uses `Make()` and fluent field methods:

```csharp
public static Schema Configure(Schema schema) => schema.Components(
    Section.Make("Product details").Columns(2).Schema(
        TextInput.Make("Name").Required().MaxLength(120),
        TextInput.Make("Price").Numeric().MinValue(0).Required(),
        Toggle.Make("IsActive").Default(true),
        DatePicker.Make("AvailableOn")
    )
);
```

Use `DotBlaze.Forms.Components` and `DotBlaze.Schemas.Components` for fields and sections. Schema needs an explicit `DotBlaze.Schemas.Schema` alias where the core database `DotBlaze.Schema` would otherwise be selected.

```csharp
public static Table<Product> Configure(Table<Product> table) => table
    .Columns(
        TextColumn.Make("Name").Searchable().Sortable(),
        TextColumn.Make("Price").Sortable(),
        TextColumn.Make("IsActive").Badge()
    )
    .Filters(SelectFilter.Make("IsActive").Options(
        new Dictionary<string, string> { ["true"] = "Active", ["false"] = "Inactive" }))
    .RecordActions(ViewAction.Make(), EditAction.Make(), DeleteAction.Make())
    .ToolbarActions(BulkActionGroup.Make(DeleteBulkAction.Make()))
    .Paginated(25);
```

Import `DotBlaze.Tables`, `.Columns`, `.Filters`, and `DotBlaze.Actions`. Only developer-declared sortable columns and filter options are accepted from requests. Search, filtering, sorting and pagination run in the database. Search uses string `Contains`; case sensitivity follows the database/provider. Columns may read declared navigation paths such as `User.Name`; eager-load those relations in `GetQuery()` when needed. Editable fields target direct model properties; repeaters also support JSON strings and typed lists.

C# adaptations: resource methods use instance overrides rather than PHP static overrides; table model types are explicit (`Table<Product>`); page routes use `Page.Route<EditProduct>(...)`; custom action callbacks use `.Handle(...)`.

## Pages and authorization

```csharp
public sealed class ListProducts : ListRecords<ProductResource>;
public sealed class CreateProduct : CreateRecord<ProductResource>;
public sealed class EditProduct : EditRecord<ProductResource>;
public sealed class ViewProduct : ViewRecord<ProductResource>;
```

Page classes can override `GetHeaderActions()` (create/delete buttons), `BeforeSave(IDictionary<string, string>)`, and `AfterSave(object)`. `BeforeSave` prepares values before validation; persistence and `AfterSave` execute in the model connection's transaction. Register paths in `GetPages()`; create/edit/view pages can use different paths while links and form submissions follow the registration. The `/{record}/delete` confirmation path is reserved.

Resources use model policies for `viewAny`, `create`, `view`, `update`, and `delete`. Missing policy abilities deny access. Override `GetQuery()` to restrict records, and `NewModel()` to set trusted values such as the authenticated owner. The same scoped query is used for lists, reads, writes, custom actions, and bulk deletion. Hiding a column or action is not a replacement for authorization.

The model must have a single primary key. Keys are resolved through EF metadata; `long`, `Guid`, and other supported scalar keys do not require an explicit key expression. Composite keys are unsupported.

Only declared, visible, enabled fields are assigned. Disabled fields use server-owned state when evaluating conditions; forged disabled values are ignored on HTTP writes and rejected by individual Live updates. Scalar conversion uses the model property type and invariant culture; empty nullable fields become null. Invalid conversion or validation leaves the record unsaved. `.Rule(...)` adds a field validator. Declaring an editable field grants assignment permission independently of `[Fillable]`; never expose privileged model properties accidentally.

## Live forms and actions

`.Live()` re-renders on field changes. `.AfterStateUpdated((data, value) => ...)` can update another form value; `.Visible(data => ...)` controls conditional fields/sections. Requests carry signed Live snapshots. Panel, page, record identity, pending action and confirmed bulk selection are locked; panel access and record policies are checked again on actions. Live components in packages can declare a stable identity with `[LiveName("package::component-name")]`.

Built-in edit/view actions navigate to their registered pages. Delete opens a native dialog with focus containment, Escape/cancel support and explicit confirmation. Custom actions can declare `.Schema(...)`, `.RequiresConfirmation()`, `.Authorize(...)`, and `.Handle(...)`; unspecified custom authorization denies access. All custom action values are validated and only declared fields reach the handler. Bulk delete supports up to 100 distinct selected records and authorizes all of them before deletion, inside a transaction.

CRUD forms and delete confirmation pages also work through normal HTTP requests. Live-only conveniences such as modal custom actions and bulk selection require JavaScript. CSS, the small dialog script, compiled Razor views and the Live component ship with the package; no app-side Tailwind scan or Node build is required.

## Relation managers

Create a manager under the resource's `RelationManagers` directory and return its type from `GetRelations()`. Managers appear on edit/view pages and use the same `Form(Schema)` and `Table(Table<T>)` builders as resources.

```csharp
public sealed class PostsRelationManager : RelationManager<User, Post>
{
    public override string Relationship => "Posts";
    public override Schema Form(Schema schema) => schema.Components(
        TextInput.Make("Title").Required(), Textarea.Make("Body").Required());
    public override Table<Post> Table(Table<Post> table) => table
        .Columns(TextColumn.Make("Title").Searchable().Sortable());
}

// On the owner resource:
public override IReadOnlyList<Type> GetRelations() => [typeof(PostsRelationManager)];
```

Import `DotBlaze.Panel.Resources.RelationManagers`. Has-many managers apply the owner's foreign key to every query and save, including forged input. Many-to-many managers use mapped EF skip navigations and the core pivot API. Creating a related record creates its association in the same transaction. Parent access, parent update permission for writes, and child policies are checked on every request. Manager types and owner identity are locked in Live snapshots. Managers are excluded from `DiscoverResources()` so they do not become standalone, unscoped routes.

For many-to-many attach/detach, override `CanAttachRecords => true`, `RecordTitleAttribute`, and `GetAttachableQuery()`. The default candidate query is empty: explicitly restrict it to records the owner may associate. `CanAttach` and `CanDetach` default to the related record's update policy. Candidate selection is searchable and returns at most 50 choices. A forged candidate ID is checked against the same query again. Detach removes the pivot, preserving the related model. See the sample `TagsRelationManager` for a complete implementation.

## Uploads and repeaters

```csharp
FileUpload.Make("CoverPath").Image().Disk("public")
    .Directory("covers").MaxSize(2048);

Repeater.Make("Links").Schema(
    TextInput.Make("Label").Required().MaxLength(100),
    TextInput.Make("Url").Required().MaxLength(500))
    .MinItems(0).MaxItems(10).DefaultItems(1).Cloneable().Reorderable();
```

`MaxSize` is in KB. Uploads use signed temporary Live files, or multipart HTTP files, then save a randomly named path on the selected storage disk. Image validation checks the file signature; SVG/HTML are not accepted by `.Image()`. Arbitrary uploads use an inert `.bin` extension. `.AcceptedFileTypes(...)` additionally checks declared MIME types. Storage paths supplied by the browser cannot reference another file. Failed database saves remove newly stored files. Existing files are deliberately retained when replaced or cleared, since another record may reference them; applications can implement their own orphan cleanup.

Repeaters support add/remove/clone/reorder controls, nested schemas, recursive validation, item counts at every level, and stripping undeclared keys. Bind to a JSON string or an array / `List<TItem>` property with a suitable EF value converter. Nested values are persisted as JSON arrays and converted to nested DTO property types. Interactive editing requires Live/JavaScript. File fields inside repeaters and disabled item fields remain unsupported.

```csharp
FileUpload.Make("Gallery").Multiple().MaxFiles(6).Image()
    .Disk("public").Directory("gallery").MaxSize(2048);

Repeater.Make("Sections").Schema(
    TextInput.Make("Title").Required(),
    Repeater.Make("Links").Schema(TextInput.Make("Url").Required()).MaxItems(10));

Repeater.Make("Lines").Relationship().OrderColumn("Position").Cloneable()
    .Schema(TextInput.Make("Description").Required(), TextInput.Make("Quantity").Numeric());
```

Multiple uploads bind to a JSON string, `string[]`, or `List<string>` with an appropriate EF converter. New selections append to retained files; individual removal and clearing are available. The server verifies retained paths against the existing record, checks every incoming file and the combined count, and rolls back newly stored files on failure.

`Relationship()` uses the field name as an EF has-many navigation; pass a navigation name to override it. Children are created, updated, and deleted inside the parent's transaction. Child policies (`view`, `create`, `update`, `delete`) are enforced, foreign keys are assigned from the parent, and foreign/duplicate child identities are rejected. Clone clears child identities recursively. `OrderColumn` persists ordering in a writable numeric child property; omit it when ordering does not need persistence. Relationships may themselves contain relationship repeaters. Parent and children must share the database connection. Single-column keys are required; use a relation manager for many-to-many/polymorphic associations. Do not declare primary/foreign keys as editable item fields.

## Import and export

Register actions on the table toolbar or list page header:

```csharp
.ToolbarActions(
    ImportAction.Make().Importer<PostImporter>().MaxRows(1000),
    ExportAction.Make().Exporter<PostExporter>().MaxRows(1000))
```

```csharp
public sealed class PostImporter : Importer<Post>
{
    public override IReadOnlyList<ImportColumn> GetColumns() => [
        ImportColumn.Make("Title").RequiredMapping(),
        ImportColumn.Make("Body").RequiredMapping()
    ];
    public override Task<Post?> ResolveRecord(Query<Post> query,
        IReadOnlyDictionary<string, string> data) =>
        query.Where(p => p.Title == data["Title"]).First();
}

public sealed class PostExporter : Exporter<Post>
{
    public override IReadOnlyList<ExportColumn> GetColumns() => [
        ExportColumn.Make("Title"), ExportColumn.Make("Body"),
        ExportColumn.Make("CreatedAt").Label("Created")
    ];
}
```

Import definitions live in `DotBlaze.Actions.Imports`; export definitions in `.Exports`. CSV imports support quoted commas/newlines, column preview and mapping, required mappings, custom `ImportColumn.Rules(...)`, and `BeforeValidate(...)`. Returning null from `ResolveRecord` creates a record; an existing record is resolved again through the resource's scoped query and update policy. Imported columns must name enabled resource form fields; upload paths cannot be imported. Every row runs normal resource form validation, tenant/owner assignment, and its own transaction. Successful rows remain saved; failures produce a downloadable CSV with row numbers and errors. Resource page hooks are not run by imports.

Import/export actions can add `.Authorize(...)` to restrict access beyond resource policies; the condition is checked again on confirmation. Exports offer a column selector and CSV/XLSX format, preserve current table search/filter/sort, and honor both resource scoping and record view policy. CSV formula prefixes are escaped; XLSX uses literal inline text cells rather than formulas. Headers/formatters are explicitly declared by the exporter, so hidden model properties are not exported implicitly.

Transfers run within the request by default. Add `.Queued(queue: "transfers", connection: "database")` to either action to dispatch through the framework queue. Start the normal queue worker for that connection and queue. A `sync` connection still executes immediately. Limits remain 5 MB input, default 1,000 rows (up to 10,000), and 10 MB output. Oversized exports are rejected. Import accepts CSV; export produces CSV and XLSX.

Queued transfers capture mapping, selected columns, format, search, filters, user and tenant. The worker reloads the user and rechecks panel/tenant/action access; downloads recheck access again. Use **Check transfer result** for the export or failed-row report. The latest 20 transfers for that user/page/tenant are restored after a page reload.

Input/results are stored privately under `storage/framework/panel-transfers`, outside the public storage disk. Web and worker processes must share this directory. Include completed artifacts in your application's retention/cleanup policy; there is no automatic expiry. Transfers use one job, not chunked resumable batches. A durable start marker prevents duplicate delivery from replaying partially committed imports. If a worker is killed mid-transfer, inspect saved rows and worker logs before submitting a new transfer; automatic retry does not replay it. Progress notifications and a notification inbox are not included.

## Tenancy

```csharp
panel.Id("workspace").Path("workspace")
    .Access(_ => Task.FromResult(Auth.Check()))
    .Tenant<Team>(ownershipRelationship: "Team", slugAttribute: "Slug")
    .Resources(typeof(ProjectResource));
```

Implement `DotBlaze.Panel.Contracts.IHasTenants` on the authenticated user:

```csharp
public Task<IEnumerable<object>> GetTenants(PanelOptions panel) { /* accessible tenants */ }
public Task<bool> CanAccessTenant(object tenant) { /* current membership check */ }
```

The panel root displays a tenant picker. Resource routes become `/workspace/{tenant}/projects/...`; omit `slugAttribute` to use the tenant's primary key. Every HTTP/Live request rechecks membership. Tenant identity is locked in Live state. `PanelContext.Current.Tenant` and `.TenantKey` expose request-scoped identity; panel definitions and plugins never hold mutable tenant state.

Resources automatically constrain their queries through the mapped belongs-to ownership relationship and force that foreign key on saves. `TenantOwnershipRelationshipName` can override the relationship for one resource. A missing ownership mapping fails closed. Set `IsScopedToTenant => false` only for explicitly global resources with their own query/policy restrictions. Relation managers inherit scope from their authorized parent; attach candidate queries still require explicit restriction. Raw queries in widgets, plugins, custom handlers, or external endpoints are not globally scoped by Panel?use the current tenant explicitly there.

The sample `/workspace` uses a user's personal workspace as a tenant and demonstrates automatic post ownership, a profile has-many manager, and a plugin. Team registration, invitations, tenant billing, and tenancy outside Panel are application responsibilities.

## Panel plugins

```csharp
public sealed class PublishingPlugin : IPlugin
{
    public string GetId() => "publishing";
    public void Register(Panel panel) => panel.Resources(typeof(PostResource));
    public Task Boot(PanelContext context) => Task.CompletedTask;
}

panel.Plugin(new PublishingPlugin());
var plugin = panel.GetPlugin("publishing");
```

Import `DotBlaze.Panel.Contracts`. `Register` configures resources/widgets before DI registration and routing. `Boot` runs after panel access and tenant resolution, once per panel in each request. Plugin IDs must be unique within a panel. Plugin instances live with panel configuration; keep user/tenant state in the scoped context, not plugin instance fields.

## Widgets and feedback

Subclass `DotBlaze.Widgets.StatsOverviewWidget`, return `Stat.Make(label, value).Description(text)` from `GetStats()`, and register the type with `.Widgets(typeof(YourStats))`. Override `CanView()` when a widget needs its own permission. Scope the widget's queries explicitly.

Use `DotBlaze.Notifications.Notification.Make().Title("Saved").Success().Send()` for flash feedback. This is distinct from the core `DotBlaze.Notification` delivery abstraction. Chart, account and custom widgets, database (bell) and broadcast notifications are described in [Panel shell](panel-shell.md).

## Existing applications and sample

The original `services.AddPanel(...)` registration and constructor-based `DotBlaze.Panel.Resource<T>` with `AddField` / `AddColumn` remain supported. Their default operation permissions still deny access. Existing named-route links must migrate from `panel.index` to `panel.admin.index`. The new primary resource API is `DotBlaze.Panel.Resources.Resource<T>`.

The working sample is `samples/SampleApp/app/Panel/Resources/Posts`, with `app/Providers/Panel/AdminPanelProvider.cs`. Start SampleApp, register/login and verify your email, then open `/admin`. Each verified user sees only their own posts. This sample policy is not a production global-admin policy; panel writes do not run the sample blog controller's mail/broadcast workflow.

## Coverage and remaining work

Implemented and exercised: package boundaries, panel providers/discovery, multiple panel paths, resource page registration, form/table/infolist configuration classes, typed scalar forms, section layouts, conditional/reactive fields, search/sort/select filters/pagination, policy checks, view/create/edit/delete, custom action forms and confirmations, atomic bulk delete, stats widgets, flash feedback, generators, a NuGet-only consumer, has-many/many-to-many relation managers, attach/detach, file uploads, nested/relationship repeaters, CSV imports with failed-row reports, CSV/XLSX exports with optional queued execution, multiple-file uploads, tenant routing/scoping, and panel plugins.

Not yet implemented: relationship selects, polymorphic relation managers, rich editors, builder fields, wizard/tabs, table inline editing/summaries/grouping/reordering, restore/force-delete/replicate actions, arbitrary custom panel pages, chart widgets, notification inbox, global search, user-menu configuration, themes/render hooks, separate auth guards, and concurrent-edit conflict detection. Standalone form/table renderers are also pending. The existence of separate packages does not imply the full Filament catalogue is implemented.

Validation in this change uses SQLite and Chromium. The existing CI database matrix can exercise panel route tests, but this change does not claim all database providers have been verified locally.

## Verification

```sh
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~Panel
python tests/panel-package-smoke.py
```

The package smoke test creates a temporary NuGet feed, installs only packed dependencies in a fresh app, runs both generators, compiles the generated classes, checks overwrite/path protection, and exercises authentication, compiled views/assets, Live validation/save, Guid keys, and typed scalar updates. It publishes nothing.

`tests/Browser/panel.e2e.js` exercises real Chromium CRUD, search, sorting, dialog focus/Escape, bulk deletion, mobile forms, upload/repeater persistence, relation creation/attach/detach, CSV imports, CSV/XLSX downloads, and tenant/plugin navigation against a running SampleApp with log mail and synchronous queue drivers.

## Screenshots

Every screenshot is taken from the real SampleApp panel in light and dark mode (the page picks the matching image). Regenerate them with `npm --prefix tests/Browser run screenshots:panel`; see [Regenerating screenshots](#regenerating-screenshots).

### Dashboard

Stats, charts and a custom widget.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/dashboard-dark.png">
  <img src="images/panel/dashboard.png" alt="Dashboard: Stats, charts and a custom widget.">
</picture>

### List page

Search, filters, column manager and record actions.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/list-dark.png">
  <img src="images/panel/list.png" alt="List page: Search, filters, column manager and record actions.">
</picture>

### Create page

A form in sections with a sticky action bar.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/create-dark.png">
  <img src="images/panel/create.png" alt="Create page: A form in sections with a sticky action bar.">
</picture>

### Edit page

The same schema filled with the record.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/edit-dark.png">
  <img src="images/panel/edit.png" alt="Edit page: The same schema filled with the record.">
</picture>

### View page

Infolist entries for a read-only record.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/view-dark.png">
  <img src="images/panel/view.png" alt="View page: Infolist entries for a read-only record.">
</picture>

### Confirmation modal

Destructive actions ask first.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/delete-modal-dark.png">
  <img src="images/panel/delete-modal.png" alt="Confirmation modal: Destructive actions ask first.">
</picture>

### Slide-over

Action forms in a modal or a slide-over.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/slide-over-dark.png">
  <img src="images/panel/slide-over.png" alt="Slide-over: Action forms in a modal or a slide-over.">
</picture>

### Tables

Column types, inline editing, summaries and grouping.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/tables-dark.png">
  <img src="images/panel/tables.png" alt="Tables: Column types, inline editing, summaries and grouping.">
</picture>

### Forms

Every field type.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/forms-create-dark.png">
  <img src="images/panel/forms-create.png" alt="Forms: Every field type.">
</picture>

### Schemas

Tabs, sections and wizards.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/schemas-tabs-dark.png">
  <img src="images/panel/schemas-tabs.png" alt="Schemas: Tabs, sections and wizards.">
</picture>

### Infolists

Entries with icons, badges, copy buttons and tabs.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/infolist-dark.png">
  <img src="images/panel/infolist.png" alt="Infolists: Entries with icons, badges, copy buttons and tabs.">
</picture>

### Notifications

Toasts and the database notification slide-over.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/database-notifications-dark.png">
  <img src="images/panel/database-notifications.png" alt="Notifications: Toasts and the database notification slide-over.">
</picture>

### Responsive

The list page on a 390px phone.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/mobile-list-dark.png">
  <img src="images/panel/mobile-list.png" alt="Responsive: The list page on a 390px phone.">
</picture>

### Regenerating screenshots

```sh
npm --prefix samples/SampleApp install
npm --prefix tests/Browser install
npx --prefix tests/Browser playwright install chromium
npm --prefix tests/Browser run screenshots:panel
```

The [script](../tests/Browser/panel.screenshots.js) builds the sample CSS and .NET app, migrates an isolated temporary SQLite database, starts the sample on a free loopback port, registers and verifies a user, creates demo records through the panel and captures 33 screens, each in light and dark mode (66 images in `docs/images/panel`). Set `BASE_URL` and `SERVER_LOG` to reuse a running app instead. The script fails if the browser reports a script error. The UI kit screenshots are generated the same way ([DotBlaze.UI](ui.md#screenshots)).


## More

- [Schemas: layouts and prime components](panel-schemas.md) and [infolists](panel-infolists.md)
- [Panel shell](panel-shell.md): widgets, notifications, navigation, user menu, custom pages and styling.
- [Actions](panel-actions.md): modals, slide-overs, action groups, bulk actions, prebuilt actions, soft deletes, import/export.
- [Tables](panel-tables.md): columns, filters, query builder, layouts, summaries, grouping, empty state and custom data.
- [Panel forms](panel-forms.md): every form field, validation rules, the builder and custom fields.
