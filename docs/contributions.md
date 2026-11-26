# Contribution Guide

- [Introduction](#introduction)
- [Repository Layout](#repository-layout)
- [Building and Testing](#building-and-testing)
    - [Running Tests on Other Databases](#running-tests-on-other-databases)
    - [Continuous Integration](#continuous-integration)
- [Coding Style](#coding-style)
    - [Shortcuts](#shortcuts)
- [Documentation](#documentation)

<a name="introduction"></a>

## Introduction

DotBlaze is developed for internal use first; the repository is the source of truth for the framework, the application template, the sample app, and this documentation. The design document is `PLAN.md` at the repository root. It explains the decisions behind the API and holds the [roadmap](roadmap.md).

<a name="repository-layout"></a>

## Repository Layout

```
src/
  DotBlaze/                        # core package: one project, one folder per module
  DotBlaze.Database.Postgres/      # driver packages for heavy dependencies
  DotBlaze.Database.MySql/
  DotBlaze.Database.SqlServer/
  DotBlaze.Storage.S3/
templates/
  dotblaze-app/                    # the `dotnet new dotblaze-app` template
samples/
  SampleApp/                    # a blog built with DotBlaze (register, login, CRUD posts)
tests/
  DotBlaze.Tests/                  # framework tests
  SampleApp.Tests/              # end-to-end tests of the sample app
docs/                           # this documentation
DotBlaze.slnx                      # solution file
```

Driver packages use the namespace `DotBlaze.Drivers` (not, for example, `DotBlaze.Storage.S3`), because a `DotBlaze.Storage` namespace would hide the `Storage` facade.

<a name="building-and-testing"></a>

## Building and Testing

You need the .NET 10 SDK, and Node.js if you want to build the frontend assets of the template or sample app.

```shell
dotnet build DotBlaze.slnx
dotnet test tests/DotBlaze.Tests
dotnet test tests/SampleApp.Tests
```

The tests are executable examples of the API, so they are a good place to look when you change behaviour. `tests/DotBlaze.Tests/TestApp.cs` builds DotBlaze's services without a web host; `tests/SampleApp.Tests` boots the sample app with `WebApplicationFactory<Program>`.

<a name="running-tests-on-other-databases"></a>

### Running Tests on Other Databases

Both test projects use SQLite by default. Set `DOTBLAZE_TEST_DB` to `pgsql`, `mysql`, or `sqlsrv`, and pass the connection settings as environment variables, the same way CI does:

```shell
export DOTBLAZE_TEST_DB=pgsql
export database__connections__pgsql__driver=pgsql
export database__connections__pgsql__host=127.0.0.1
export database__connections__pgsql__database=dotblaze
export database__connections__pgsql__username=postgres
export database__connections__pgsql__password=postgres

dotnet test tests/DotBlaze.Tests
dotnet test tests/SampleApp.Tests
```

> [!WARNING]
> Run the two test projects one after the other, not in parallel: both reset the same database.

The S3 storage test runs when `DOTBLAZE_TEST_S3_ENDPOINT` points at an S3-compatible server such as MinIO (see the CI workflow for the exact setup).

<a name="continuous-integration"></a>

### Continuous Integration

`.github/workflows/ci.yml` runs on every push and pull request:

- **sqlite**: both test projects on SQLite, the S3 test against MinIO, and a template smoke test. The smoke test packs `src/DotBlaze`, installs the template, creates an app with `dotnet new dotblaze-app`, builds it, runs `migrate` and `db:check`, and builds its CSS and JavaScript with npm.
- **databases**: both test projects against PostgreSQL 17, MySQL 8.4, and SQL Server 2022.

If you change the template, make sure the smoke test still passes.

<a name="coding-style"></a>

## Coding Style

Follow the design principles in `PLAN.md`:

- **Use what .NET already has and wrap it in a Laravel-style API.** DotBlaze does not rewrite routing, dependency injection, the ORM, or templating.
- **Support both styles.** Every facade is a thin static front for a service in the container, so constructor injection always works as well.
- **Testable from day one.** A facade that talks to the outside world gets a `Fake()` with assertions.
- **Convention over configuration.** Providers, models, migrations, seeders, jobs, and listeners are discovered from the application assembly.

Keep comments short and use them to explain *why*, not *what*. All code, comments, and documentation are written in English.

<a name="shortcuts"></a>

### Shortcuts

When code takes a deliberate shortcut with a known limit, it is marked with a comment in this form, so the debt is easy to find:

```csharp
// shortcut: simple English pluralization rules (no irregular words), use [Table] for other cases.
```

<a name="documentation"></a>

## Documentation

The rules for these pages are in [docs/readme.md](readme.md). In short: one topic per file, a `# Title` followed by a list of links to the sections, an `<a name="..."></a>` anchor before every `##`/`###` heading, and **only what the code does today**. Planned features get a short "Not Yet Available" note that names the roadmap phase. Prefer code samples taken from `samples/SampleApp` or the tests.
