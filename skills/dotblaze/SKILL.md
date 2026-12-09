---
name: dotblaze
description: Build, debug, and test DotBlaze applications on ASP.NET Core. Use when working with DotBlaze, its dotblaze CLI, Model<T>, FormRequest<T>, Blade C# templates, Live components, or DotBlaze Panel resources. Covers application setup, routing, CRUD, migrations, validation, authorization, interactive UI, and tests. DotBlaze resembles Laravel, Livewire, and Filament but uses its own C# APIs.
---

# DotBlaze

Implement the smallest complete feature using the application's existing DotBlaze conventions. Respond in the user's language.

## Start here

1. Read the project's instructions, `.csproj`, `Program.cs`, relevant providers, and the nearest working feature. Determine the application namespace, installed DotBlaze version, database driver, and whether views use Blade. Do not assume the consumer has this framework repository checked out.
2. Identify the files the change needs: routes, controller or Live component, request validation, policy, model, migration, views, and tests. Add only the parts the feature needs.
3. Read the relevant documentation from the topic map below, then verify uncertain APIs against the matching version's source or existing tests. Laravel/Livewire/Filament concepts are useful analogies, not API specifications.
4. Preserve the project's existing stack. Do not replace DotBlaze conventions with a new repository layer, SPA, raw EF migration workflow, or unrelated framework.

## Documentation lookup

In the framework repository, read `docs/<topic>.md`, `samples/SampleApp`, and `tests/SampleApp.Tests`. In a consumer application, start with its own working code; use the [upstream documentation directory](https://github.com/dotblaze/framework/tree/1.x/docs) for missing guidance. Append the filenames below to `https://github.com/dotblaze/framework/blob/1.x/docs/` for individual pages.

These references describe the 1.x family (.NET 10). Check the installed package version before copying an API; the moving `1.x` branch may be newer than the application. Prefer source/docs at the matching release when available. If reference access is unavailable, state the uncertainty instead of inventing a signature. Read only the topics needed for the task.

| Task | Documentation filenames |
|---|---|
| Setup and a complete CRUD feature | `installation.md`, `structure.md`, `examples.md` |
| Startup and configuration | `lifecycle.md`, `configuration.md`, `providers.md` |
| HTTP endpoints | `routing.md`, `controllers.md`, `requests.md`, `responses.md`, `middleware.md` |
| Validation and security | `validation.md`, `authentication.md`, `authorization.md`, `csrf.md`, `api-tokens.md` |
| Persistence | `models.md`, `models-relationships.md`, `queries.md`, `migrations.md`, `database.md` |
| Views and assets | `blade.md`, `views.md`, `frontend.md`, `vite.md`, `ui.md`, `icons.md` |
| Standalone builders | `components.md`, `components-actions.md`, `components-forms.md`, `components-infolists.md`, `components-tables.md`, `components-widgets.md`, `components-schemas.md` |
| Live components | `live.md`, `live-essentials-components.md`, `live-essentials-forms.md`, `live-advanced-security.md` |
| Live islands | `live-features-islands.md`, `live-blade-island.md` |
| Admin panels | `panel-getting-started.md`, `panel-resources-overview.md`, `panel-tables.md` |
| Background work | `queues.md`, `events.md`, `scheduling.md`, `console.md` |
| Integrations | `mail.md`, `notifications.md`, `filesystem.md`, `http-client.md`, `cache.md` |
| Optional AI and MCP packages | `ai-sdk.md`, `mcp.md`, `package-compatibility.md` |
| Tests and fakes | `testing.md`, `http-tests.md`, `database-testing.md`, `mocking.md`, `live-essentials-testing.md` |
| Other topics or unsupported features | `README.md`, `documentation.md`, `roadmap.md` |

## Application conventions

- Bootstrap with `DotBlaze.Application.Create(args)` and `app.Run()`. Keep `public partial class Program;` for application tests.
- Business code belongs under `app/`; configuration is C# under `config/`; routes under `routes/`; views under `resources/views/`; migrations, factories, and seeders under `database/`.
- Route files are compiled C# classes with `Map()` methods called from a `RouteServiceProvider`, not dynamically loaded PHP scripts. Follow existing provider registration.
- Extend `BaseController` for controller helpers, `Model<T>` for active-record models, `FormRequest<T>` for request validation, and `Provider` for service providers.
- Read the project's global usings before choosing imports. Copy the application's actual namespaces, not `SampleApp` or tutorial `Blog` namespaces.
- Use `Env` through configuration classes for environment-specific values. Never commit `.env`, expose secrets, or regenerate an existing `APP_KEY` as a routine setup step.
- Add optional driver/Panel/Testing packages only when needed and keep versions compatible with the installed framework.

## Commands

Run application commands from the target application directory, not the framework repository root. Inspect existing files before invoking generators; do not use `--force` without explicit permission to overwrite them.

For a requested new application:

```sh
dotnet new install DotBlaze.Templates
dotnet tool install --global DotBlaze.Cli
dotblaze new Blog
```

Use the requested name instead of `Blog`. Match template/tool versions when the project requires a specific release. In an existing application, skip installation and scaffolding that have already been done.

```sh
dotblaze list
dotblaze route:list
dotblaze make:live Counter
dotblaze serve --watch
```

Check a command's `--help` before assuming generator flags. Runtime commands have a fallback such as `dotnet run -- route:list`; built-in CLI `make:*` generators do not all exist in the application's runtime registry. Panel-owned generators do run through the application.

Before running migrations, confirm the configured database is the intended target. Never run `migrate:fresh`, `migrate:reset`, destructive rollbacks, or seeders against existing data without explicit authorization. `dotblaze migrate` applies pending hand-written migrations; do not substitute `dotnet ef migrations add`.

## HTTP, CRUD, and persistence

Use the existing feature as the template. Typical route expressions are:

```csharp
// Inside the route class's Map() method; PostController must already exist.
Route.Get<PostController>("/posts", c => c.Index).Name("posts.index");
```

For resource controllers, use `Route.Resource<PostController>("/posts", parameter: "post")` instead of duplicating their individual routes. Apply the appropriate authentication middleware and keep record-level authorization in policies/actions.

- Keep route parameter names aligned with model-bound action parameters (`post` for `Post post`).
- Validate input through `FormRequest<T>.Rules(RuleSet<T> r)` and the project's FluentValidation rules. Authorization is separate from validation and authentication.
- Authorize a record before reading restricted data or modifying it, for example `await Authorize("update", post)` in a controller action.
- Persist only intended fields, such as `await post.Update(new { request.Title, request.Body })`. Mark user-editable model properties `[Fillable]`; set ownership, roles, and other trusted values on the server, not from client input.
- Await persistence and query operations. Use the framework's relationship loading, pagination, and transaction APIs as appropriate; do not issue per-row queries for lists.
- Follow the existing `[Migration("...")]` identifier convention and implement `Migration.Up()`/`Down()` with `Schema`. Match columns, relationships, nullability, and indexes to the model. Do not edit already-applied migrations to change existing deployments.
- Return the established view/JSON/redirect shape and use named routes. Preserve error, not-found, and validation behavior.
- Include CSRF protection for cookie-authenticated mutations; do not disable middleware to make a form work.

## Blade and Live UI

Blade files end in `.blade.html` but contain **C# expressions**, not PHP. All views, including package views and shared imports, use Blade. Follow the existing layout and helper syntax; escape untrusted output and do not render it as raw HTML.

For interactive UI:

- Extend `LiveComponent` under `app/Live/`, using the namespace `<App>.LiveComponents`, not `<App>.Live` (which hides the `Live` facade).
- Put the view at `resources/views/live/<kebab-case-name>.blade.html` or `.blade.html`, with one root element. Use `live:*` directives, not Livewire's `wire:*` syntax.
- For a one-file component, either override `Render()` with `Html("""...""")` (sandboxed template: properties without `Model.`, no method calls or child components) or write a single file component: a `resources/views/live/<kebab-case-name>.blade.html` starting with `@code { ... }`, from which the build generates `<App>.LiveComponents.<PascalName>`. `ViewFile("live.name")` selects another view in dot notation. See `live-essentials-components.md`.
- The layout needs `Live.Scripts()` once; it already includes Alpine. Do not add a second Alpine runtime.
- Public get/set properties travel to the browser as state. Do not store secrets in them. Treat client state and action arguments as untrusted, validate them, and authorize each sensitive action. Use `[Locked]` for server-owned state where appropriate, but not as a substitute for authorization.
- Preserve stable component/list keys, loading/error feedback, labels, keyboard behavior, and the project's UI components.
- For islands, uploads, navigation, or nesting, read the specific feature docs rather than extrapolating from Livewire.

## Panel

When an admin panel is requested, reuse an existing panel before generating another. With `DotBlaze.Panel` installed:

```sh
dotblaze make:panel Admin
dotblaze make:panel-resource Product --generate --view
```

The model must already exist and compile. Generated providers initially deny access: define the user access rule and model policies rather than allowing everyone. `--generate` uses EF metadata and only eligible explicitly `[Fillable]` writable scalar properties; review the generated fields and set ownership separately.

Follow the generated resource layout: resource class, `Schemas/`, `Tables/`, and `Pages/` under `app/Panel/Resources/<Plural>/`; provider under `app/Providers/Panel/`. Ensure discovery uses the application's actual assembly and namespace. Read DotBlaze's signatures rather than copying Filament PHP APIs.

## Verification and completion

- Build the changed application/project and run its relevant tests. Use existing test infrastructure; `DotBlaze.Testing` provides `TestApp<Program>`, HTTP assertions, fakes, and database helpers.
- Models and facades need an active service scope outside requests; use `app.Run(...)` in application tests. `RefreshDatabase()` drops tables: use only an isolated test database, never the application's real database.
- For data mutations, cover a valid request, invalid input, and unauthorized/other-user access. Check persistence and response/redirect behavior. Test Live actions with the framework's Live testing helpers.
- In the framework repository, the main suites are `dotnet test tests/DotBlaze.Tests`, `dotnet test tests/SampleApp.Tests`, and `dotnet test tests/DotBlaze.Cli.Tests`; choose the affected suite(s). External-driver and browser checks need their documented infrastructure.
- For frontend changes, use the target project's existing package scripts. Framework Live runtime changes require rebuilding `src/DotBlaze/Live/Assets/` from `src/DotBlaze/Live`; UI/Panel assets are built from `src/DotBlaze.UI`. Rebuild the .NET application to embed updated assets.
- Finish with changed files, commands actually run and their outcomes, and any unverified behavior or required migration/configuration step. Do not claim a passing build or test without running it.

### Standalone builders

Ordinary `LiveComponent` subclasses can implement `IHasComponents` explicitly, expose `ComponentState Components`, and declare named builders in `DefineComponents`. Render with async `ComponentViews` helpers inside `.db-components`; include `ComponentAssets.Styles/Scripts`, Live and UI assets once. No PanelProvider or Resource is needed (renderers currently ship in DotBlaze.Panel). Reauthorize mutations; keep declarations out of public Live actions. See `docs/components.md` and `/components` in SampleApp for supported features and limits.
