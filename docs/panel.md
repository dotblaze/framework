# DotBlaze.Panel

> Use builders outside the admin panel: [Standalone components](components.md) (Actions, Forms, Infolists, Tables, Widgets and Schemas).

An optional admin framework using resource definitions, schemas, tables, actions, pages, and panel providers. Forms and tables run through DotBlaze Live; authentication, policies, model persistence, CSRF, and UI components come from the existing framework.

The architectural reference is [Filament's 4.x branch](https://github.com/filamentphp/filament/tree/819374ac7576ba02cbb05c3d4b51664f6e7ca455), pinned to commit `819374ac7576ba02cbb05c3d4b51664f6e7ca455`. This is a C# implementation of the resource-oriented structure and fluent configuration pattern, **not complete Filament feature parity or a PHP compatibility layer**. Start with [Getting started](panel-getting-started.md) or browse the [documentation index](documentation.md).

## Packages

Install `DotBlaze.Panel` to bring in its dependencies. Every module is packaged separately, under the repository's existing `src/` convention:

| Filament package | DotBlaze package | Current responsibility |
|---|---|---|
| panels | DotBlaze.Panel | Providers, routing, resources, pages, Live runtime, generators, compiled Blade views and assets |
| schemas | DotBlaze.Schemas | Component trees, columns, sections, visibility |
| forms | DotBlaze.Forms | Field definitions, state rules and validation |
| tables | DotBlaze.Tables | Columns, search, ordering, filters and pagination |
| actions | DotBlaze.Actions | Record actions, action forms, confirmations and bulk action definitions |
| infolists | DotBlaze.Infolists | Read-only text, icon, image, color, code, key-value and repeatable entries |
| widgets | DotBlaze.Widgets | Stats, charts and custom dashboard widgets |
| notifications | DotBlaze.Notifications | Toast, database and broadcast notifications |
| support | DotBlaze.Support | Declared property paths and invariant scalar conversion |

The component packages provide definitions reusable by application code. The current renderer and Live integration belong to Panel; standalone form/table rendering outside Panel is not yet supplied. These source packages are not automatically published to NuGet.

## Install and generate

Build an admin panel for an existing model, grant a user access, and open the first resource. [Read the getting started guide](panel-getting-started.md).

## Panel provider

Define the URL, login behavior, access rule and resource discovery in a panel provider. [Read the panel configuration guide](panel-configuration-panel-configuration.md).

### Panel login

`.Login()` enables a branded sign-in page at the panel's path, such as `/admin/login`. Set `.LoginRouteSlug("sign-in")` to use `/admin/sign-in`. Panels without `.Login()` use the application's configured login URL. All panels share the application's user accounts and session.

The form supports email, password and remember me. The panel checks its access rule before signing in the user. Accounts with confirmed two-factor authentication complete a second step on the same page using an authenticator or recovery code. Successful sign-in returns to the requested panel URL, or the panel dashboard for direct visits. The default sign-out action posts to `/admin/logout` and returns to the panel login page.

For a custom Blade form, pass its view path to `.Login("/Views/Admin/SignIn.blade.html")`. The view receives a `PanelLoginView` with the panel, email, remember selection, error message and challenge state. Post to `Panel.LoginPath` with an antiforgery token. Use `email`, `password` and `remember` for sign-in, or `code` for the second factor.

### Multi-factor authentication

Give users a choice of an authenticator app or an email code, and manage enrollment from the panel profile. [Read the multi-factor authentication guide](panel-users-multi-factor-authentication.md).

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

A resource connects a model to a table, a form, an infolist and the URLs that display them. The product example below delegates each definition to its own class. [Read the overview guide](panel-resources-overview.md).

## Pages and authorization

```csharp
public sealed class ListProducts : ListRecords<ProductResource>;
public sealed class CreateProduct : CreateRecord<ProductResource>;
public sealed class EditProduct : EditRecord<ProductResource>;
public sealed class ViewProduct : ViewRecord<ProductResource>;
```

Page classes can override `GetHeaderActions()` (create/delete buttons), `BeforeSave(IDictionary<string, string>)`, and `AfterSave(object)`. `BeforeSave` prepares values before validation; persistence and `AfterSave` execute in the model connection's transaction. Register paths in `GetPages()`; create/edit/view pages can use different paths while links and form submissions follow the registration. The `/{record}/delete` confirmation path is reserved.

Resources use model policies for `viewAny`, `create`, `view`, `update`, and `delete`. Missing policy abilities deny access. Override `GetQuery()` to restrict records, and `NewModel()` to set trusted values such as the authenticated owner. The same scoped query is used for lists, reads, writes, custom actions, and bulk deletion. Hiding a column or action is not a replacement for authorization.

Resource routes use the primary key columns in EF metadata order. Single keys keep their existing format. Composite keys use a URL-safe Base64 representation of a JSON array of formatted scalar values. Treat the route identifier as opaque. Lookups apply every part to the scoped query. You can override `RecordKeyNames` for a stable, unique combination of direct properties. Never put confidential values in a route key.

Nested resource relationships, tenant ownership and pivot attach/detach still require single-column relationship keys.

Only declared, visible, enabled fields are assigned. Disabled fields use server-owned state when evaluating conditions; forged disabled values are ignored on HTTP writes and rejected by individual Live updates. Scalar conversion uses the model property type and invariant culture; empty nullable fields become null. Invalid conversion or validation leaves the record unsaved. `.Rule(...)` adds a field validator. Declaring an editable field grants assignment permission independently of `[Fillable]`; never expose privileged model properties accidentally.

## Live forms and actions

`.Live()` re-renders on field changes. `.AfterStateUpdated((data, value) => ...)` can update another form value; `.Visible(data => ...)` controls conditional fields/sections. Requests carry signed Live snapshots. Panel, page, record identity, pending action and confirmed bulk selection are locked; panel access and record policies are checked again on actions. Live components in packages can declare a stable identity with `[LiveName("package::component-name")]`.

Built-in edit/view actions navigate to their registered pages. Delete opens a native dialog with focus containment, Escape/cancel support and explicit confirmation. Custom actions can declare `.Schema(...)`, `.RequiresConfirmation()`, `.Authorize(...)`, and `.Handle(...)`; unspecified custom authorization denies access. All custom action values are validated and only declared fields reach the handler. Bulk delete supports up to 100 distinct selected records and authorizes all of them before deletion, inside a transaction.

CRUD forms and delete confirmation pages also work through normal HTTP requests. Live-only conveniences such as modal custom actions and bulk selection require JavaScript. CSS, the small dialog script, compiled Blade views and the Live component ship with the package; no app-side Tailwind scan or Node build is required.

## Relation managers

Use a relation manager when editors need a table of children on an owner’s view or edit page. [Read the managing relationships guide](panel-resources-managing-relationships.md).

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

Use a tenant-aware panel when the same user can work in more than one team or workspace. [Read the multi-tenancy guide](panel-users-multi-tenancy.md).

## Panel plugins

Keep model rules and application services in their domain module. A module can contribute panel resources through an `IPlugin` while the application provider controls which modules are installed. [Read the modular architecture (ddd) guide](panel-advanced-modular-architecture-ddd.md).

## Widgets and feedback

Subclass `DotBlaze.Widgets.StatsOverviewWidget`, return `Stat.Make(label, value).Description(text)` from `GetStats()`, and register the type with `.Widgets(typeof(YourStats))`. Override `CanView()` when a widget needs its own permission. Scope the widget's queries explicitly.

Use `DotBlaze.Notifications.Notification.Make().Title("Saved").Success().Send()` for flash feedback. This is distinct from the core `DotBlaze.Notification` delivery abstraction. Chart, account and custom widgets, database (bell) and broadcast notifications are described in [Panel shell](panel-shell.md).

## Existing applications and sample

The original `services.AddPanel(...)` registration and constructor-based `DotBlaze.Panel.Resource<T>` with `AddField` / `AddColumn` remain supported. Their default operation permissions still deny access. Existing named-route links must migrate from `panel.index` to `panel.admin.index`. The new primary resource API is `DotBlaze.Panel.Resources.Resource<T>`.

The working sample is `samples/SampleApp/app/Panel/Resources/Posts`, with `app/Providers/Panel/AdminPanelProvider.cs`. Start SampleApp, register/login and verify your email, then open `/admin`. Each verified user sees only their own posts. This sample policy is not a production global-admin policy; panel writes do not run the sample blog controller's mail/broadcast workflow.

## Coverage and remaining work

Implemented and exercised: package boundaries, panel providers/discovery, multiple panel paths, resource page registration, form/table/infolist configuration classes, typed scalar forms, section layouts, conditional/reactive fields, search/sort/select filters/pagination, policy checks, view/create/edit/delete, custom action forms and confirmations, atomic bulk delete, stats widgets, flash feedback, generators, a NuGet-only consumer, has-many/many-to-many relation managers, attach/detach, file uploads, nested/relationship repeaters, CSV imports with failed-row reports, CSV/XLSX exports with optional queued execution, multiple-file uploads, tenant routing/scoping, and panel plugins.

See the guides for the current scope of [nested resources](panel-resources-nested-resources.md), [global search](panel-resources-global-search.md), [resource page widgets](panel-resources-using-widgets-on-resource-pages.md) and [clusters](panel-navigation-clusters.md). Standalone form and table renderers outside Panel remain pending.

Validation in this change uses SQLite and Chromium. The existing CI database matrix can exercise panel route tests, but this change does not claim all database providers have been verified locally.

## Verification

```sh
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~Panel
python tests/panel-package-smoke.py
```

The package smoke test creates a temporary NuGet feed, installs only packed dependencies in a fresh app, runs both generators, compiles the generated classes, checks overwrite/path protection, and exercises authentication, compiled views/assets, Live validation/save, Guid keys, and typed scalar updates. It publishes nothing.

`tests/Browser/panel.e2e.js` exercises real Chromium CRUD, search, sorting, dialog focus/Escape, bulk deletion, mobile forms, upload/repeater persistence, relation creation/attach/detach, CSV imports, CSV/XLSX downloads, and tenant/plugin navigation against a running SampleApp with log mail and synchronous queue drivers.

## Screenshots

The [topic screenshots](panel-forms-text-input.md) can be regenerated separately with `npm --prefix tests/Browser run screenshots:panel -- --topics-only`. Every screenshot is taken from the real SampleApp panel in light and dark mode (the page picks the matching image). Regenerate them with `npm --prefix tests/Browser run screenshots:panel`; see [Regenerating screenshots](#regenerating-screenshots).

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
