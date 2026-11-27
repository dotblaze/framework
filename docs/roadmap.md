# Roadmap

- [Introduction](#introduction)
- [Versioning](#versioning)
- [Phases](#phases)
    - [Completed](#completed)
    - [Planned](#planned)
- [Known Gaps](#known-gaps)

<a name="introduction"></a>

## Introduction

DotBlaze is built in **vertical slices**: Phase 2 built a small blog (`samples/SampleApp`) end to end with a minimal version of every module, so the API design was tested by a real application first. Each later phase completes one area of the framework.

The documentation describes only what exists today. When a page mentions a feature that is not built, it says so in a "Not Yet Available" note; larger gaps are listed under [Known Gaps](#known-gaps).

<a name="versioning"></a>

## Versioning

The current version of every DotBlaze package is `0.1.0`, set in one place (`src/Directory.Build.props`). DotBlaze is used **internally first**. The packages are ready to publish, but they are not on nuget.org yet, and breaking changes may happen in any release before `1.0`. See [Installation](installation.md) for how to build the packages locally, and [Releasing](contributions.md#releasing) for how they are published.

<a name="phases"></a>

## Phases

<a name="completed"></a>

### Completed

| Phase | Contents |
|---|---|
| 0 | Solution, CI, the `dotblaze-app` template, and `samples/SampleApp` (a blog). |
| 1 | Core: bootstrap, `ServiceScope`, facades with `Fake()` (stored per async flow), providers, `Config`, `Log`, `Crypt`, `Hash`. Support helpers: `Str`, `Arr`, `Collection`. |
| 2 | Vertical slice: `Route` + MVC controllers + view helpers + Tailwind/Alpine; minimal `Model<T>`; the `Schema` builder and `migrate`; `FormRequest`; basic auth (`Auth`, `auth`/`guest` middleware, login/register/logout written in the sample app). |
| 3 | Full database layer: relationships, casts, appends, timestamps, soft deletes, model events, multiple connections, MySQL and SQL Server, `migrate:rollback`/`migrate:fresh`, `db:check`. |
| 4 | Queues (built in-house): `sync` and `database` drivers, worker, retry/backoff, `failed_jobs`; `Event` and listeners, including queued listeners. |
| 5 | The `Http` client and `Storage` (local, public, and S3 disks). |
| 6 | The `dotblaze` CLI tool (`new`, `serve`, `make:*` generators including `make:auth`, forwarding to the application); application-defined commands with Laravel-style signatures. |
| 7 | [Mail](mail.md) (MailKit: smtp, log, array) and [Notifications](notifications.md) (mail, database, broadcast over SignalR, queued per channel); [Gate and policies](authorization.md); remember-me tokens; [login rate limiting](rate-limiting.md); [password reset](passwords.md); [email verification](verification.md); [signed URLs](urls.md). |
| 8 | [Live components](live.md) MVP: `LiveComponent`, signed snapshots, `/_live/update`, `live:click`/`live:submit`/`live:model`, rendering with morphdom, validation, `make:live`. |
| 9 | Advanced live components: events (`Dispatch`, `[On]`), lifecycle hooks, loading states, polling, file uploads, lazy loading, nested components, the Alpine `$live` bridge; the sample app is interactive (live search, live post form with cover upload, notification bell). |
| 10 | [Redis](redis.md) (`DotBlaze.Redis`): queue driver, cache store, shared Data Protection keys, SignalR backplane; the [`Cache`](cache.md) facade with atomic counters, locks, and `Cache.Fake()`; the rate limiter on the cache; `cache:clear`; documentation for every module. |

After Phase 10, the remaining Laravel features were built:

| Area | Contents |
|---|---|
| HTTP | A [comparison with Laravel](compare-with-laravel.md); [middleware parameters](middleware.md#middleware-parameters); [middleware groups](middleware.md#middleware-groups) (`web`, `api`) with `csrf`, `trim-strings`, [`throttle`](middleware.md#throttling-requests), and [`cache.headers`](middleware.md); [persistent middleware](live.md#persistent-middleware) for live components and uploads; [maintenance mode](configuration.md#maintenance-mode) (`down`/`up`); [password confirmation](authentication.md#password-confirmation); [session](session.md); [localization](localization.md). |
| Database | The [query builder](queries.md) (joins, grouping, raw expressions, upserts, chunking); [simple and cursor pagination](pagination.md); bulk updates and deletes; [observers](models.md#observers); [model factories](models-factories.md); the [database cache store](cache.md). |
| Events and queues | [Wildcard listeners and subscribers](events.md); events dispatched after commit; [job chaining, batching](queues.md#job-chaining), [job middleware](queues.md#job-middleware), and [unique jobs](queues.md#unique-jobs); the [task scheduler](scheduling.md); [broadcasting](broadcasting.md) of events on public, private, and presence channels. |
| Auth | [API tokens](api-tokens.md), [two-factor authentication](two-factor.md), and [social login](socialite.md). |
| Tooling | [`DotBlaze.Testing`](testing.md) (HTTP, database, and live component tests); [Blade templates](blade.md) (`.blade.html`, compiled to Razor at build time) and sandboxed [string templates](blade.md#rendering-templates-from-strings) for templates stored in the database; [Blade-style components](views.md#components) and `<live:counter />` tags; [`Process`](processes.md); `Str.Ulid()`; [package development](packages.md); [Tinker](console.md#tinker); NuGet packaging, a template package, and a [release workflow](contributions.md#releasing); an API review that made the framework's plumbing internal. |

> [!NOTE]
> Locally, the tests run on SQLite and the local disk. The CI workflow (`.github/workflows/ci.yml`) also runs them on PostgreSQL, MySQL, and SQL Server, against an S3-compatible server (moto), Mailpit (SMTP), and Redis, and runs the live components in Chromium; all of these jobs pass.

<a name="planned"></a>

### Planned

- **Publishing to nuget.org.** Everything is prepared, using NuGet Trusted Publishing. A maintainer still has to choose a license, add the `NUGET_USER` secret, and push a version tag; see [Releasing](contributions.md#releasing).
- **Declaring the API stable (`1.0`).** Use DotBlaze in internal projects first, then freeze the public API.

<a name="known-gaps"></a>

## Known Gaps

These Laravel features are not built and are not planned yet:

- Inertia starter kits (React or Vue). DotBlaze's front end is Blade or Razor views, Tailwind, and Alpine, with [live components](live.md).
- Dashboards like Horizon's, Telescope, and Pulse. (Horizon's worker supervisors are available as `queue:manager`.)
- First-party packages like Scout (full-text search) and Cashier (billing).
- Interactive prompts (`ask`, `confirm`), tables, and progress bars in console commands.
