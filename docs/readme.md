# DotBlaze Documentation

- [Start Here](#start-here)
- [Find a Working Example](#find-a-working-example)
- [Topic Example Index](#topic-example-index)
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
| Understand a request | [Lifecycle](lifecycle.md), [routing](routing.md), [controllers](controllers.md) | `dotblaze route:list` |
| Store and validate data | [Models](models.md), [migrations](migrations.md), [validation](validation.md) | `dotblaze migrate`, `dotblaze db:check` |
| Protect an endpoint | [Authentication](authentication.md), [authorization](authorization.md), [CSRF](csrf.md) | Guest, owner, other-user, and invalid-input tests |
| Build an integration | [HTTP client](http-client.md), [queues](queues.md), [mail](mail.md), [AI SDK](ai-sdk.md) | The topic's fakes and expected results |
| Review team requests and schedule reports | [Editorial setup](operations.md#run-the-editorial-example), [team requests](operations.md#team-requests), [reports](operations.md#reports-and-translations) | [Operations tests](../tests/SampleApp.Tests/OperationsTest.Acceptance.cs) |
| Calculate invoices and post recurring entries | [Business libraries](business.md#calculation-and-rendering), [package directory](package-directory.md#local-previews) | [Business tests](../tests/SampleApp.Tests/BusinessTest.cs) |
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
| Project guidance | [Laravel translation](compare-with-laravel.md#complete-translation-example), [contributing examples](contributions.md#documenting-a-complete-example), [available APIs versus roadmap](roadmap.md#using-available-apis-today) |

<a name="contribution-guidelines"></a>

## Contribution Guidelines

- One topic per file. The file name is the page slug (`routing.md` → `/docs/{version}/routing`).
- Topic pages start with a `# Title`, followed by a bullet list linking to their sections. Each `##`/`###` heading is preceded by `<a name="slug"></a>` so links stay stable when a heading changes. `documentation.md` is the site's navigation manifest and retains its list format.
- Link to other pages with relative links, e.g. `[queues](queues.md#dispatching-jobs)`.
- Use `dotblaze <command>` in application command examples and `dotblaze serve` to start the app. Explain direct `dotnet run -- ...` usage as a CLI fallback; published applications use `dotnet App.dll ...`.
- Document only what the code does today. Features that are not built yet go in a short "Not Yet Available" note; larger gaps are listed on the roadmap (`roadmap.md#known-gaps`).
- Code samples must compile against the current API. Prefer examples from `samples/SampleApp`.
- A complete sample supplies filenames, imports, custom types, registration, configuration, inputs, execution commands, and expected results. Label a method-body excerpt as an excerpt.
- Name prerequisites explicitly: template files, earlier tutorial sections, optional packages, a migrated database, worker processes, or a running external service.
- Include invalid-input or failure behavior where it affects how the sample should be used. Never replace error handling with an unexplained `catch`.
- Distinguish a fake/self-check from a live integration check. State which one was actually run when updating a page.
