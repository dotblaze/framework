# Roadmap

- [Introduction](#introduction)
- [Versioning](#versioning)
- [Phases](#phases)
    - [Completed](#completed)
    - [Planned](#planned)
- [Other Known Gaps](#other-known-gaps)

<a name="introduction"></a>

## Introduction

DotBlaze is built in **vertical slices**: Phase 2 built a small blog (`samples/SampleApp`) end to end with a minimal version of every module, so the API design was tested by a real application first. Each later phase completes one area of the framework.

The documentation describes only what exists today. When a page mentions a feature that is planned but not built, it says so in a "Not Yet Available" note that names the phase below.

<a name="versioning"></a>

## Versioning

The current version of every DotBlaze package is `0.1.0`. DotBlaze is used **internally first**: the packages are not published to nuget.org, and breaking changes may happen in any release until the API is declared stable after Phase 10. See [Installation](installation.md) for how to build the packages locally.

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

After Phase 10: a [comparison with Laravel](compare-with-laravel.md); [middleware parameters](middleware.md#middleware-parameters); [middleware groups](middleware.md#middleware-groups) (`web`, `api`) with the `csrf`, `trim-strings`, and [`throttle`](middleware.md#throttling-requests) middleware and `routes/api.cs`; [persistent middleware](live.md#persistent-middleware) for live components.

> [!NOTE]
> Locally, the tests run on SQLite and the local disk. The CI workflow (`.github/workflows/ci.yml`) also runs them on PostgreSQL, MySQL, and SQL Server, against an S3-compatible server (moto), Mailpit (SMTP), and Redis, and runs the live components in Chromium; all of these jobs pass.

<a name="planned"></a>

### Planned

All ten phases are complete; DotBlaze is ready for internal projects. After this, the API is reviewed and declared stable before the packages are published. The gaps below are the candidates for what comes next.

<a name="other-known-gaps"></a>

## Other Known Gaps

These are not tied to a specific phase yet:

- Model factories (seeders exist, factories do not).
- `Str.Ulid()`.
- A task scheduler (Laravel's `schedule:run`).
- `DotBlaze.Testing`: `ActingAs(user)`, fluent HTTP assertions (`Post(...).AssertRedirect(...)`), and fakes that reach requests served by `WebApplicationFactory`.
- API token authentication, two-factor authentication, and social login (separate packages).
- Queue job chaining and batching, unique jobs, and job middleware.
- A database cache store (only `memory` and `redis` exist).
- Localization, a general session, broadcasting of events (not only notifications), and maintenance mode (`down`/`up`).
- Publishing the packages to NuGet once the API is declared stable.
