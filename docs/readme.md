# DotBlaze Documentation

- [Start Here](#start-here)
- [Find a Working Example](#find-a-working-example)
- [Topic Example Index](#topic-example-index)
- [Package walkthroughs](#package-walkthroughs)
- [Contribution Guidelines](#contribution-guidelines)

<a name="start-here"></a>

## Start Here

Start with [Installation](installation.md), then build the [complete blog application](examples.md). It supplies every model, migration, request, policy, controller, route, view, and HTTP test needed for a working CRUD feature. The full table of contents is in [documentation.md](documentation.md).

Read [sample conventions](examples.md#sample-conventions) before copying snippets. Examples use a .NET 10 application named `Blog`; replace its namespace consistently. Individual topic examples are alternatives unless explicitly described as extensions.

<a name="find-a-working-example"></a>

## Find a Working Example

| Goal | Start with | Verify with |
|---|---|---|
| Build your first feature | [Complete application](examples.md) | Its [HTTP test](examples.md#automated-http-tests) |
| Build a Vue or React post editor | [Inertia starter](inertia.md#complete-example), [file imports](inertia.md#uploads) | [HTTP tests](../tests/SampleApp.Tests/InertiaTest.cs) and [browser test](../tests/Browser/spa.e2e.js) |
| Understand a request | [Lifecycle](lifecycle.md), [routing](routing.md), [controllers](controllers.md) | `dotblaze route:list` |
| Store and validate data | [Models](models.md), [migrations](migrations.md), [validation](validation.md) | `dotblaze migrate`, `dotblaze db:check` |
| Protect an endpoint | [Authentication](authentication.md), [authorization](authorization.md), [CSRF](csrf.md) | Guest, owner, other-user, and invalid-input tests |
| Build an integration | [HTTP client](http-client.md), [queues](queues.md), [mail](mail.md), [AI SDK](ai-sdk.md) | The topic's fakes and expected results |
| Review team requests and schedule reports | [Editorial setup](operations.md#run-the-editorial-example), [team requests](operations.md#team-requests), [reports](operations.md#reports-and-translations) | [Operations tests](../tests/SampleApp.Tests/OperationsTest.Acceptance.cs) |
| Calculate invoices and post recurring entries | [Business libraries](business.md#calculation-and-rendering), [package directory](package-directory.md#application-packages) | [Business tests](../tests/SampleApp.Tests/BusinessTest.cs) |
| Learn from executable source | [`SampleApp`](../samples/SampleApp) | [`SampleApp.Tests`](../tests/SampleApp.Tests) |
| Generate code as an AI agent | [Learning map](examples.md#learning-map) | Public signatures in [`src`](../src), then matching [`tests`](../tests) |

<a name="topic-example-index"></a>

## Topic Example Index

These relative links work in the repository and jump directly to a complete example or walkthrough. Use the rest of each topic for its API reference.

| Area | Examples |
|---|---|
| Getting started | [Installation](installation.md#first-working-feature), [complete blog](examples.md), [configuration](configuration.md#complete-example), [file layout](structure.md#complete-feature-file-map), [lifecycle](lifecycle.md#complete-example), [deployment](deployment.md#complete-example) |
| HTTP | [Routes](routing.md#complete-example), [controllers](controllers.md#complete-example), [requests](requests.md#complete-example), [responses](responses.md#complete-example), [middleware](middleware.md#complete-example), [URLs](urls.md#complete-example) |
| Forms and state | [Validation](validation.md#complete-example), [CSRF](csrf.md#complete-example), [cookies](cookies.md#complete-example), [sessions](session.md#complete-example), [errors](errors.md#complete-example) |
| User interface | [Views](views.md#complete-example), [Blade](blade.md#complete-example), [live components](live.md#complete-example), [UI form kit](ui.md#complete-example), [icons](icons.md#complete-example), [frontend](frontend.md#complete-example), [Vite](vite.md#complete-example), [localization](localization.md#complete-example) |
| Identity and access | [Authentication](authentication.md#complete-example), [authorization](authorization.md#complete-example), [API tokens](api-tokens.md#complete-example), [password resets](passwords.md#complete-example), [verification](verification.md#complete-example), [two-factor](two-factor.md#complete-example), [social login](socialite.md#complete-example), [hashing](hashing.md#complete-example), [encryption](encryption.md#complete-example) |
| Database | [Transactions](database.md#complete-example), [queries](queries.md#complete-example), [migrations](migrations.md#complete-example), [seeding](seeding.md#complete-example), [pagination](pagination.md#complete-example), [Redis](redis.md#complete-example) |
| Models | [Persistence](models.md#complete-example), [relationships](models-relationships.md#complete-example), [casts](models-mutators.md#complete-example), [serialization](models-serialization.md#complete-example), [factories](models-factories.md#complete-example) |
| Application services | [Providers](providers.md#complete-example), [facades](facades.md#complete-example), [events](events.md#complete-example), [console](console.md#complete-example), [queues](queues.md#complete-example), [scheduling](scheduling.md#complete-example), [packages](packages.md#complete-example) |
| Utilities | [Collections](collections.md#complete-example), [helpers](helpers.md#complete-example), [pipelines](pipelines.md#complete-example), [context](context.md#complete-example), [dates](dates.md#complete-example), [logging](logging.md#complete-example), [processes](processes.md#complete-example) |
| Integrations | [Scout](scout.md#complete-example), [Cache](cache.md#complete-example), [filesystem](filesystem.md#complete-example), [HTTP client](http-client.md#complete-example), [mail](mail.md#complete-example), [notifications](notifications.md#complete-example), [broadcasting](broadcasting.md#complete-example), [rate limits](rate-limiting.md#complete-example), [images](images.md#complete-example), [AI SDK](ai-sdk.md#complete-example) |
| Dashboards | [Horizon](horizon.md#complete-example), [Pulse](pulse.md#complete-example), [Telescope](telescope.md#complete-example) |
| Testing | [Setup](testing.md#complete-example), [HTTP](http-tests.md#complete-example), [database](database-testing.md#complete-example), [fakes](mocking.md#complete-example) |
| Project guidance | [Laravel translation](compare-with-laravel.md#complete-translation-example), [contributing examples](contributions.md#documenting-a-complete-example), [remaining verification](roadmap.md#known-gaps) |

<a name="package-walkthroughs"></a>

## Package walkthroughs

Use the [package directory](package-directory.md) for the full inventory. These links jump to worked examples. Start at the top of each guide for prerequisites. The C# fixtures use a checkout of this repository. Run database examples only against isolated test databases.

<a name="using-the-guides-with-a-coding-agent"></a>

### Using the guides with a coding agent

1. Find the exact package ID in the [directory](package-directory.md). Check the target framework, host dependencies and whether a local build is required. Follow the linked declarations for the overloads available in this checkout.
2. Read the setup and integration steps before copying the example. For xUnit examples, keep the fixture and assertions in the test project. Move the operation into the appropriate application service, request handler or job. Resolve identities, permissions and configuration from the host.
3. Run the existing regression test first to establish a baseline. The example filter works after you add the named test file. Check that the runner actually selected the intended test. Run database examples one driver at a time with separate disposable databases.
4. Keep a failure case alongside the successful path. For example, [Form Builder](form-builder.md#integration) rejects a hidden field and [Data Grid](data-grid.md#integration) rolls back a stale batch. Verify the stored state after the error.

<a name="verification-scope"></a>

### Verification scope

The 45 C# fixture examples were compiled and run in the framework test project. PostgreSQL, MySQL, SQL Server and Oracle used isolated database servers. The S3 example uses a fake disk and the separate endpoint test ran against a local S3-compatible server. The CLI and template walkthroughs used generated projects and locally built packages. Simulated model, geocoding and billing responses cover application behavior only. The HTTP request bodies illustrate the SampleApp handlers.

<a name="developer-tools"></a>

### Developer tools

- [DotBlaze.Cli](cli.md#complete-example) — DotBlaze CLI
- [DotBlaze.Templates](templates.md#complete-example) — Application, package and Panel templates
- [DotBlaze.Tinker](tinker.md#complete-example) — Interactive C# with Tinker
- [DotBlaze.Support](support.md#complete-example) — Property paths and scalar values

<a name="database-drivers-and-storage"></a>

### Database drivers and storage

- [DotBlaze.Database.MySql](database-mysql.md#complete-example) — MySQL driver
- [DotBlaze.Database.Postgres](database-postgres.md#complete-example) — PostgreSQL driver
- [DotBlaze.Database.SqlServer](database-sql-server.md#complete-example) — SQL Server driver
- [DotBlaze.Database.Oracle](database-oracle.md#complete-example) — Oracle Database driver
- [DotBlaze.Storage.S3](storage-s3.md#complete-example) — S3 object storage

<a name="workspaces-and-access"></a>

### Workspaces and access

- [DotBlaze.Settings](settings.md#complete-example) — Typed settings and revisions
- [DotBlaze.Tenancy](tenancy.md#complete-example) — Tenant context and isolation
- [DotBlaze.Health](health.md#complete-example) — Liveness and readiness checks
- [DotBlaze.Panel.Teams](panel-teams.md#complete-example) — Teams and invitations
- [DotBlaze.Panel.SavedFilters](panel-saved-filters.md#complete-example) — Private table views
- [DotBlaze.Permission](permission.md#complete-example) — Scoped roles and permissions
- [DotBlaze.ActivityLog](activity-log.md#complete-example) — Transactional activity history
- [DotBlaze.Panel.Permission](panel-permission.md#complete-example) — Role management in Panel
- [DotBlaze.Panel.ActivityLog](panel-activity-log.md#complete-example) — Record activity timelines
- [DotBlaze.Passkeys](passkeys.md#complete-example) — Login with a fingerprint, face or security key
- [DotBlaze.Impersonate](impersonation.md#complete-example) — Read-only support sessions

<a name="apis-and-publishing"></a>

### APIs and publishing

- [JSON:API resources](json-api.md#complete-example) — Standard API responses with includes and sparse fields
- [DotBlaze.OpenApi](openapi.md#complete-example) — OpenAPI contracts
- [DotBlaze.Passport](passport.md#complete-example) — OAuth authorization and consent
- [DotBlaze.Webhook](webhooks.md#complete-example) — Webhook outbox and retries
- [DotBlaze.Pennant](pennant.md#complete-example) — Feature flags and gradual rollout
- [DotBlaze.LocalizationManager](localization-manager.md#complete-example) — Translation overrides
- [DotBlaze.SEO](seo.md#complete-example) — Page metadata and structured data
- [DotBlaze.Sitemap](sitemap.md#complete-example) — Publishing a sitemap

<a name="files-and-reports"></a>

### Files and reports

- [DotBlaze.MediaLibrary](media-library.md#complete-example) — Private media and thumbnails
- [DotBlaze.Excel](excel.md#complete-example) — CSV and XLSX exchange
- [DotBlaze.Pdf](pdf.md#complete-example) — Text and HTML to PDF
- [DotBlaze.Report](report.md#complete-example) — Grouped reports and exports
- [DotBlaze.Backup](backup.md#complete-example) — Snapshots and restore checks

<a name="workflows-and-panel-integrations"></a>

### Workflows and Panel integrations

- [DotBlaze.Workflow](workflow.md#complete-example) — Approval workflows
- [DotBlaze.Document](document.md#complete-example) — Document revisions and approval
- [DotBlaze.Automation](automation.md#complete-example) — Event triggers and retryable actions
- [DotBlaze.FormBuilder](form-builder.md#complete-example) — Versioned forms and answers
- [DotBlaze.DataGrid](data-grid.md#complete-example) — Editable data grids
- [DotBlaze.AI.Panel](ai-panel.md#complete-example) — Permission-aware AI summaries
- [DotBlaze.Panel.Operations](panel-operations.md#complete-example) — Operations dashboard and report jobs

<a name="business-packages"></a>

### Business packages

- [DotBlaze.Money](money.md#complete-example) — Money and currency conversion
- [DotBlaze.Invoice](invoice.md#complete-example) — Invoice totals and numbering
- [DotBlaze.Recurring](recurring.md#complete-example) — Recurring schedules
- [DotBlaze.Cashier](cashier.md#complete-example) — Subscription billing and reconciliation
- [DotBlaze.Geography](geography.md#complete-example) — Distances and geocoding
- [DotBlaze.Barcode](barcode.md#complete-example) — QR codes and EAN-13
- [DotBlaze.Revision](revision.md#complete-example) — Versioned snapshots
- [DotBlaze.Comments](comments.md#complete-example) — Discussions and mentions
- [DotBlaze.Notice](notice.md#complete-example) — Announcements and receipts

<a name="contribution-guidelines"></a>

## Contribution Guidelines

- One topic per file. The file name is the page slug (`routing.md` → `/docs/{version}/routing`).
- Topic pages start with a `# Title`, followed by a bullet list linking to their sections. Each `##`/`###` heading is preceded by `<a name="slug"></a>` so links stay stable when a heading changes. `documentation.md` is the site's navigation manifest and retains its list format.
- Link to other pages with relative links, e.g. `[queues](queues.md#dispatching-jobs)`.
- Use `dotblaze <command>` in application command examples and `dotblaze serve` to start the app. Explain direct `dotnet run -- ...` usage as a CLI fallback; published applications use `dotnet App.dll ...`.
- Document only what the code does today. Features that are not built yet go in a short "Not Yet Available" note; larger gaps are listed on the roadmap (`roadmap.md#not-built-yet`).
- Code samples must compile against the current API. Prefer examples from `samples/SampleApp`.
- A complete sample supplies filenames, imports, custom types, registration, configuration, inputs, execution commands, and expected results. Label a method-body excerpt as an excerpt.
- Name prerequisites explicitly: template files, earlier tutorial sections, optional packages, a migrated database, worker processes, or a running external service.
- Include invalid-input or failure behavior where it affects how the sample should be used. Never replace error handling with an unexplained `catch`.
- Distinguish a fake/self-check from a live integration check. State which one was actually run when updating a page.
