# DotBlaze Documentation

- [Start Here](#start-here)
- [Find a Working Example](#find-a-working-example)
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
| Learn from executable source | [`SampleApp`](../samples/SampleApp) | [`SampleApp.Tests`](../tests/SampleApp.Tests) |
| Generate code as an AI agent | [Learning map](examples.md#learning-map) | Public signatures in [`src`](../src), then matching [`tests`](../tests) |

<a name="contribution-guidelines"></a>

## Contribution Guidelines

- One topic per file. The file name is the page slug (`routing.md` → `/docs/{version}/routing`).
- Every page starts with a `# Title`, followed by a bullet list linking to its sections. Each `##`/`###` heading is preceded by `<a name="slug"></a>` so links stay stable when a heading changes.
- Link to other pages with relative links, e.g. `[queues](queues.md#dispatching-jobs)`.
- Use `dotblaze <command>` in application command examples and `dotblaze serve` to start the app. Explain direct `dotnet run -- ...` usage as a CLI fallback; published applications use `dotnet App.dll ...`.
- Document only what the code does today. Features that are not built yet go in a short "Not Yet Available" note; larger gaps are listed on the roadmap (`roadmap.md#known-gaps`).
- Code samples must compile against the current API. Prefer examples from `samples/SampleApp`.
- A complete sample supplies filenames, imports, custom types, registration, configuration, inputs, execution commands, and expected results. Label a method-body excerpt as an excerpt.
- Name prerequisites explicitly: template files, earlier tutorial sections, optional packages, a migrated database, worker processes, or a running external service.
- Include invalid-input or failure behavior where it affects how the sample should be used. Never replace error handling with an unexplained `catch`.
- Distinguish a fake/self-check from a live integration check. State which one was actually run when updating a page.
