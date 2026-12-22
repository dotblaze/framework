# Contribution Guide

- [Introduction](#introduction)
- [Repository Layout](#repository-layout)
- [Building and Testing](#building-and-testing)
    - [Running Tests on Other Databases](#running-tests-on-other-databases)
    - [Continuous Integration](#continuous-integration)
- [Coding Style](#coding-style)
    - [Shortcuts](#shortcuts)
- [Documentation](#documentation)
- [Releasing](#releasing)
- [Documenting a Complete Example](#documenting-a-complete-example)

<a name="introduction"></a>

## Introduction

DotBlaze is developed for internal use first. The repository is the source of truth for the framework, the application template, the sample app, and this documentation. What is planned next is on the [roadmap](roadmap.md).

<a name="repository-layout"></a>

## Repository Layout

```
src/
  Directory.Build.props            # version and NuGet metadata shared by every package
  DotBlaze/                        # core package: one project, one folder per module
  DotBlaze.Cli/                    # the `dotblaze` .NET tool
  DotBlaze.Database.Postgres/      # driver packages for heavy dependencies
  DotBlaze.Database.MySql/
  DotBlaze.Database.SqlServer/
  DotBlaze.Storage.S3/
  DotBlaze.Redis/
  DotBlaze.Testing/                # HTTP, database, and live component test helpers
  DotBlaze.Tinker/                 # `dotblaze tinker` (brings Roslyn, so it is optional)
  DotBlaze.Image/                  # raster image processing (brings Magick.NET, so it is optional)
  DotBlaze.AI/                     # AI agents, media generation and retrieval (optional)
templates/
  dotblaze-app/                    # the `dotnet new dotblaze-app` template
  DotBlaze.Templates.csproj        # packs the template
samples/
  SampleApp/                       # a blog built with DotBlaze
tests/
  DotBlaze.Tests/                  # framework tests
  DotBlaze.TestPackage/            # a small package, for the package discovery tests
  DotBlaze.Cli.Tests/              # CLI tests
  SampleApp.Tests/                 # end-to-end tests of the sample app
  Browser/                         # Playwright tests of the sample app in Chromium
docs/                              # this documentation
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

Both test projects use SQLite by default. Set `DOTBLAZE_TEST_DB` to `pgsql`, `mysql`, `sqlsrv`, or `oracle` and pass connection settings as environment variables. The [CI matrix](../.github/workflows/ci.yml) shows all four configurations. For the separate Oracle live test also set `DOTBLAZE_TEST_ORACLE_CONNECTION_STRING` to the disposable schema.

> [!WARNING]
> Use an empty disposable database or schema. Both projects drop tables when resetting the database. Run the projects one after the other. Use a dedicated database on SQL Server and keep system databases such as `master` out of the test configuration.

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

For a focused check, run `dotnet test tests/DotBlaze.Tests --filter FullyQualifiedName~DatabaseDriverTest`. Four cases generate identity and pagination SQL offline. The fifth checks the selected driver against the configured database, including nested transaction rollback, committed upserts and identity preservation.

SMTP, Redis and S3 disk tests report a skip when their service variable is absent or blank. A configured but unreachable endpoint fails the test. For S3 use a disposable [Moto server and dotblaze bucket](integration-checks.md#local), then run `dotnet test tests/DotBlaze.Tests --filter FullyQualifiedName~S3_disk` with `DOTBLAZE_TEST_S3_ENDPOINT` set in the same shell. The SMTP test uses `DOTBLAZE_TEST_SMTP_HOST` for [Mailpit](https://mailpit.axllent.org).

For Redis, `DOTBLAZE_TEST_REDIS` accepts a host or `host:port`. This example uses a private random port and exercises cache isolation, queues, shared keys, sessions and the SignalR backplane.

```shell
(
  set -eu
  redis=$(docker run --rm -d -p 127.0.0.1::6379 redis:7)
  trap 'docker stop "$redis" >/dev/null' EXIT
  export DOTBLAZE_TEST_REDIS=$(docker port "$redis" 6379/tcp)
  dotnet test tests/DotBlaze.Tests --filter 'FullyQualifiedName~CacheTest.Redis_|FullyQualifiedName~RedisQueueTest'
  dotnet test tests/SampleApp.Tests --filter 'FullyQualifiedName~SessionDriverTest|FullyQualifiedName~BroadcastBackplaneTest'
)
```

`tests/Browser/live.e2e.js` drives the sample app in Chromium with Playwright. Start the sample with `mail:default=log` and `queue:default=sync`, its output in a log file, then run `npm install && npx playwright install chromium && SERVER_LOG=<log file> npm test` in `tests/Browser`; the `browser` job in CI shows the exact steps.

<a name="continuous-integration"></a>

### Continuous Integration

`.github/workflows/ci.yml` runs on every push and pull request:

- **sqlite**: all test projects on SQLite, the S3 test against moto (an S3-compatible server), the SMTP test against Mailpit, the Redis tests, and a template smoke test. The smoke test packs `src/DotBlaze`, installs the template, creates an app with `dotnet new dotblaze-app`, builds it, runs `migrate` and `db:check`, and builds its CSS and JavaScript with npm.
- **databases**: both test projects against PostgreSQL 17, MySQL 8.4, SQL Server 2022 and Oracle Free 23.
- **browser**: the sample app in Chromium (`tests/Browser/live.e2e.js`), exercising live components end to end.

If you change the template, make sure the smoke test still passes.

`templates/Directory.Build.targets` makes the template project in this checkout reference the local framework and its Blade build targets. Generated applications use the NuGet reference in `templates/dotblaze-app/DotBlazeApp.csproj`.

<a name="coding-style"></a>

## Coding Style

Follow these design principles:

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

The rules for these pages are in [docs/readme.md](readme.md). In short: one topic per file, a `# Title` followed by a list of links to the sections, an `<a name="..."></a>` anchor before every `##`/`###` heading, and **only what the code does today**. Missing features get a short "Not Yet Available" note; larger gaps are listed on the [roadmap](roadmap.md#not-built-yet). Prefer code samples taken from `samples/SampleApp` or the tests.

<a name="releasing"></a>

## Releasing

The release version starts with `VersionPrefix` in `src/Directory.Build.props`. When bumping it, update the template project and all first-party references in the app, package and package test templates together. Keep every project in the [package directory](package-directory.md) and solution. Run the [deployment checks](package-readiness.md) for application packages in the same release.

Run these checks from the repository root with PowerShell, Python 3 and the .NET 10 SDK. Pick an empty output directory. The commands use the source version and publish nothing.

```powershell
python tests/test_release.py
./tests/verify-feed.ps1 -Pack -Feed artifacts
python tests/package-smoke.py --feed artifacts
dotnet test tests/SampleApp.Tests --logger "trx;LogFileName=application-packages.trx" --results-directory TestResults
python tests/application-packages-smoke.py --feed artifacts --trx TestResults/application-packages.trx
```

Omit `-Pack` to verify an existing feed. For a prerelease, pass the same version to the PowerShell command with `-Version` and to both smoke tests with `--version`. The scripts stage the templates in a temporary directory and leave the checkout unchanged.

The **Publish** workflow runs all three SQLite test projects before packaging. It checks the exact package list, internal dependencies, MIT license, repository metadata, README, XML documentation and symbols. It builds a separate consumer for each library and installs the CLI to check its version. It then tests application package migrations, checks the regression report and builds an app with a generated package from the same feed. Only verified artifacts proceed to upload.

Use **Actions > Publish > Run workflow** for a dry run. Manual runs use `<VersionPrefix>-ci.<run>.<attempt>` and never publish, even when run on a tag. Only a pushed tag matching the source version can publish. Both `v1.5.1` and `v1.5.1-beta.1` are valid for a source version of `1.5.1`.

Publishing uses [NuGet Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing), not a stored API key. The nuget.org policy for the `DotBlaze` owner trusts the workflow file `publish.yml` in `dotblaze/framework`. On a tag, `NuGet/login` exchanges GitHub's OIDC token for an API key that is valid for one hour. Do not rename the workflow file, because the policy names it.

To publish a new version, push a tag, for example `git tag v1.5.1 && git push origin v1.5.1`. The version comes from the tag, and new applications created from the template reference that same version.

The one-time setup is done: the repository secret `NUGET_USER` holds the nuget.org profile name (not the email address) of the account that created the policy, and the `DotBlaze` organization has a confirmed email address. Without either, `NuGet/login` fails with HTTP 400 and nothing is pushed.

The packages' README is the repository's `README.md`. nuget.org does not resolve relative links or images, and shows images only from [trusted domains](https://learn.microsoft.com/nuget/nuget-org/package-readme-on-nuget-org#allowed-domains-for-images-and-badges), so links into this private repository do not work there.

A version on nuget.org cannot be replaced, only unlisted, so check the manual run's packages first.

<a name="documenting-a-complete-example"></a>

## Documenting a Complete Example

Use [the complete application](examples.md) as the format for a multi-file example:

1. State the target runtime, application namespace, package requirements, and existing files it depends on.
2. Show full file contents for new types. For additions to existing classes, name the exact method where the code belongs.
3. Include route/provider registration, schema changes, configuration, and a form or request that actually invokes the feature.
4. Give commands and expected output, including one relevant invalid-input or authorization result.
5. Link the implementation and an executable test. If a check needs an external service, distinguish it from the fake-based check.

For example, the source of the blog's validation rules is [`PostRequest.cs`](../samples/SampleApp/app/Http/Requests/PostRequest.cs), while [`TestingPackageTest.cs`](../tests/SampleApp.Tests/TestingPackageTest.cs) demonstrates HTTP validation assertions. From the repository root, run that focused test class:

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~TestingPackageTest
```

Do not present pseudocode such as `CreateYourClient()`, an undeclared `user`, or `...` as a complete application. Such excerpts can remain in API reference sections when the surrounding text identifies the application-owned pieces. Document the current C# API rather than mechanically translating a Laravel example.
