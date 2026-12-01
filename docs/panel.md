# DotBlaze.Panel (MVP)

An optional resource-based admin panel at `/admin`. One resource defines the form, table, query scope and permissions; the package supplies shared views and routes. The MVP is server-rendered and works without JavaScript. It reuses DotBlaze models, authentication, CSRF protection and DotBlaze.UI components, not a separate frontend or ORM.

## Try the sample

From `samples/SampleApp`:

```sh
dotnet run -- migrate
dotnet run --urls http://localhost:5080
```

Use the sample's existing registration/login and email-verification flow, then visit `http://localhost:5080/admin` (or the **Panel** navigation link). The sample uses its configured mail transport; no fixed demo credentials or verification bypass are added. Create a post in the panel, search or sort the list, edit it, and open its delete confirmation page.

The sample's provider permits verified users; **each sees only their own posts**, not an administrative view of every user. This is a demonstration policy, not a recommended production administrator policy. Panel saves dispatch model lifecycle events, but do not call the sample blog controller's notification/broadcast workflow.

## Template versus sample

- `src/DotBlaze.Panel`: reusable NuGet package, compiled views and embedded CSS; no application models, sample users or database migrations.
- `templates/dotblaze-panel`: an **item template** generating only `PanelServiceProvider.cs` for an existing app. Access defaults to denied; no demo data or Post resource.
- `samples/SampleApp/app/Panel/PostResource.cs`: working Post implementation, with ownership scope and the existing Post policy.
- The standard `dotblaze-app` template remains unchanged; a panel is opt-in.

Once the packages are available in your configured NuGet source:

```sh
dotnet add package DotBlaze.Panel
dotnet new install DotBlaze.Templates
dotnet new dotblaze-panel -n YourAppNamespace -o app/Providers
```

For development from this checkout, use a project reference to `src/DotBlaze.Panel/DotBlaze.Panel.csproj` and install the local `templates/dotblaze-panel` template. The new package is not automatically published by adding it to this repo.

Set `-n` to your application's root namespace. Configure the existing app login (`dotblaze make:auth` if needed). Change the generated provider's `CanAccess` callback and register resources; never generate a second provider when `AddPanel` is already registered. Package installation alone does not activate panel routes.

```csharp
services.AddPanel(panel =>
{
    panel.Title = "Control panel";
    panel.CanAccess = _ => Gate.Allows("viewPanel"); // define this gate in your application
    panel.Resource<ProductResource>();
});
```

Both `CanAccess` and the resource operation permissions deny by default, in every environment. Resources are explicitly registered, never exposed by scanning every model.

## Resource contract

Extend `Resource<TModel>` (where the model inherits `Model<TModel>`) and implement:

- `Slug`: unique lowercase URL segment, e.g. `products`.
- `Label`: navigation/table label.
- `Key`: expression selecting a single `long` identifier.
- `Query()`: scope records to those this user may access. **Applied to list, edit, update and delete**, not only the visible table.
- `CanView()` and `CanCreate()`: opt into list/form access.
- `CanEdit(record)` and `CanDelete(record)`: authorize individual operations, e.g. with existing Gate policies.
- Optional `Search(query, term)` for database-side searching.
- Optional `NewModel()` to set trusted fields such as the authenticated owner.

Define fields and columns in the constructor:

```csharp
AddField(p => p.Name, "Name", required: true, maxLength: 255);
AddField(p => p.Description, "Description", FieldKind.Textarea, maxLength: 20000);
AddField(p => p.Status, "Status", FieldKind.Select, required: true,
    options: new Dictionary<string, string> { ["draft"] = "Draft", ["published"] = "Published" });
AddColumn(p => p.Name, "Name", sortable: true);
AddColumn(p => p.Id, "ID", sortable: true);
```

Fields currently bind **string properties only**. Required, maximum length and select membership are validated on the server. Only declared fields are assigned; unexpected submitted keys cannot change ownership or IDs. Declaring a field explicitly grants write access to that property, independently of `[Fillable]`; never declare an ID, owner, credential or privileged property as an editable field. Domain invariants still belong in the model/application; there is not yet a custom form-validation hook.

Tables use database-side pagination (15 rows), search and allowlisted sort columns. Ordering uses the key as a tie-breaker. Invalid sort/direction/page/search inputs return 400. Validation failures return 422 with the form values and field errors. CSRF protection remains on every write. Delete requires a separate confirmation page, then an authorized POST; confirmation GET never mutates data.

## Views and styling

The package ships compiled Razor views and renders DotBlaze.UI controls. Its authenticated asset routes serve only the two embedded CSS files; there are no dynamic filesystem paths, external CDN dependencies or required Node builds. It does not change the application's UI assets or override templates.

The panel is responsive, with labelled fields, linked validation errors, a skip link, keyboard focus indicators and table headers. The MVP deliberately has no JavaScript widgets and no Live updates.

## Boundaries

One panel at `/admin`, long keys, string fields, create/edit/delete, search/sort/pagination. No multi-tenancy, relation managers, bulk actions, uploads, advanced field types, dashboards/charts, custom pages, or plugin system. Concurrent edits currently use the model's normal save semantics (no additional conflict detection). Use a real administrator gate before deploying a global backoffice.

## Tests

```sh
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~Panel
```

Integration tests exercise real routes, compiled views, CSRF, validation, encoding, ownership boundaries and database-backed queries. They run with the same database matrix as the existing SampleApp tests.
