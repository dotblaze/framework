# Configuration

- [Introduction](#introduction)
- [Configuration Files](#configuration-files)
- [Environment Configuration](#environment-configuration)
    - [The .env File](#the-env-file)
    - [Overriding Values With Environment Variables](#overriding-values-with-environment-variables)
    - [Configuration Priority](#configuration-priority)
    - [Determining the Current Environment](#determining-the-current-environment)
- [Accessing Configuration Values](#accessing-configuration-values)
    - [Setting Values at Runtime](#setting-values-at-runtime)
    - [Constructor Injection](#constructor-injection)
- [Framework Configuration Keys](#framework-configuration-keys)
- [Maintenance Mode](#maintenance-mode)

<a name="introduction"></a>

## Introduction

All configuration files for a DotBlaze application are stored in the `config` directory. Like Laravel, each file covers one area of the framework: `app.json`, `auth.json`, `broadcasting.json`, `cache.json`, `database.json` (including Redis connections), `filesystems.json`, `mail.json`, and `queue.json` in a new application.

Under the hood, DotBlaze loads these files into ASP.NET Core's `IConfiguration`, so everything the .NET configuration system offers (environment variables, `appsettings.json`, user secrets, command line arguments) keeps working.

<a name="configuration-files"></a>

## Configuration Files

The file name becomes the first segment of every key in that file. Given `config/app.json`:

```json
{
  "name": "Blog",
  "locale": "en"
}
```

the values are available as `app.name` and `app.locale`. Nested objects add more segments, so `"connections": { "sqlite": { "database": "..." } }` in `config/database.json` becomes `database.connections.sqlite.database`.

You may add your own files. A file at `config/services.json` is available under the `services.` prefix without any registration. Files are loaded in alphabetical order, and keys are case-insensitive.

> [!NOTE]
> The template's project file copies `config/*.json` to the build output (`<Content Update="config/*.json" CopyToOutputDirectory="PreserveNewest" />`), so the files are also present in a published application.

<a name="environment-configuration"></a>

## Environment Configuration

It is often helpful to have different values per environment: a local SQLite database during development, PostgreSQL in production, a different password on every server.

<a name="the-env-file"></a>

### The .env File

A config value may contain `${NAME}` placeholders. DotBlaze replaces each placeholder with the environment variable of that name when the config files are loaded:

```json
{
  "connections": {
    "pgsql": { "driver": "pgsql", "host": "127.0.0.1", "database": "dotblaze", "username": "postgres", "password": "${DB_PASSWORD}" }
  }
}
```

Before loading the config files, DotBlaze reads the `.env` file in the application root and adds its entries to the process environment, like Laravel's `.env`:

```ini
# Lines starting with # are comments.
DB_PASSWORD="secret"
AWS_ACCESS_KEY_ID=...
AWS_SECRET_ACCESS_KEY=...
AWS_BUCKET=blog-uploads
```

A few rules worth knowing:

- Values may be wrapped in single or double quotes; the quotes are removed.
- `.env` **never overwrites** a variable that already exists in the environment. A real environment variable always wins.
- A placeholder for a variable that does not exist becomes an empty string (Laravel's `env()` would return `null`).
- Placeholders are replaced once, at startup. Changing `.env` requires a restart.

Your `.env` file should not be committed to source control, since each developer and server may need a different environment. The template's `.gitignore` already excludes it; commit a `.env.example` with the variable names (and safe defaults) instead.

<a name="overriding-values-with-environment-variables"></a>

### Overriding Values With Environment Variables

Every config key can also be set directly with an environment variable, using `__` (two underscores) in place of each dot. This is standard ASP.NET Core behaviour and needs no placeholder in the JSON file:

```shell
# Overrides "name" in config/app.json
export app__name="Blog (staging)"

# Overrides the PostgreSQL host in config/database.json
export database__connections__pgsql__host=db.internal
```

The CI workflow configures its test databases this way.

When the application is started as a web server, command line arguments work too: `dotblaze serve -- --app:name=Demo`. Arguments passed to a [console command](console.md) are not added to the configuration.

<a name="configuration-priority"></a>

### Configuration Priority

The `config/*.json` files have the **lowest** priority. From lowest to highest:

1. `config/*.json` (with `${NAME}` placeholders expanded).
2. `appsettings.json` and `appsettings.{Environment}.json`, if you add them. The template does not create these files.
3. User secrets (Development only).
4. Environment variables, such as `app__name`.
5. Command line arguments (web server only).

<a name="determining-the-current-environment"></a>

### Determining the Current Environment

The environment name comes from ASP.NET Core's `ASPNETCORE_ENVIRONMENT` (or `DOTNET_ENVIRONMENT`) variable and defaults to `Production`. `dotblaze serve` uses `Development` only when a launch profile sets it; the template does not include one, so set it yourself while developing:

```shell
export ASPNETCORE_ENVIRONMENT=Development
```

In `Development`, ASP.NET Core shows the detailed exception page. In any other environment DotBlaze shows an error page without details instead; the `debug` option in `config/app.json` overrides this (see [Error Handling](errors.md#configuration)). You may check the environment in a [provider](providers.md) through `app.Environment.IsDevelopment()`.

<a name="accessing-configuration-values"></a>

## Accessing Configuration Values

Use the `Config` facade anywhere in your application. Like Laravel's `config()` helper, it uses dot notation: the file name followed by the keys inside it.

```csharp
var name = Config.Get<string>("app.name");

// With a fallback when the key is missing:
var lifetime = Config.Get("auth.lifetime", 120);
```

`Get<T>` converts the value to `T` (configuration values are stored as strings), and returns `default(T)` when the key is missing. The overload with a fallback infers `T` from the fallback.

The template's `HomeController` reads the application name this way:

```csharp
public class HomeController : BaseController
{
    public IActionResult Index() => View(model: Config.Get<string>("app.name"));
}
```

<a name="setting-values-at-runtime"></a>

### Setting Values at Runtime

`Config.Set` changes a value at runtime:

```csharp
Config.Set("queue.default", "sync");
```

The value is a string (or `null`). As in Laravel, it applies to the whole running application, not only to the current request, and it is not written back to the JSON file. Its main use is in tests.

<a name="constructor-injection"></a>

### Constructor Injection

The `Config` facade is a thin wrapper around `IConfiguration`, which you may inject instead. `IConfiguration` uses `:` as the separator rather than `.`:

```csharp
public class ReportService(IConfiguration config)
{
    public string Locale => config["app:locale"] ?? "en";
}
```

Providers receive the configuration directly in `Register(IServiceCollection services, IConfiguration config)`. See [Service Providers](providers.md).

<a name="framework-configuration-keys"></a>

## Framework Configuration Keys

These are the keys DotBlaze itself reads. The database, queue, and storage pages explain their sections in detail.

| Key | Default | Purpose |
|---|---|---|
| `app.name` | the assembly name | Application name; used by the welcome page and as the Data Protection application name. |
| `app.key` | `${APP_KEY}` | The application key for encryption, cookies, CSRF, and signed URLs. Create one with `key:generate`. See [Encryption](encryption.md#configuration). |
| `app.keys_path` | `storage/framework/keys` | Without `app.key`: the folder where generated Data Protection keys are stored. See [Deployment](deployment.md#data-protection-keys). |
| `app.locale` | `en` | The default [locale](localization.md): translations, the culture of dates and numbers, and validation messages. |
| `auth.login` | `/login` | Where unauthenticated users are redirected. |
| `auth.home` | `/` | Where authenticated users are redirected by the `guest` middleware. |
| `auth.lifetime` | `120` | Auth cookie lifetime in minutes (sliding). |
| `auth.model` | the only `IAuthenticatable` class | Full type name of the user model; needed only when the app has more than one. |
| `hashing.iterations` | `600000` | PBKDF2 iterations used by `Hash.Make`. See [Hashing](hashing.md). |
| `database.default`, `database.connections.*` | | See [Database](database.md). |
| `queue.default`, `queue.connections.*` | `sync` | See [Queues](queues.md). |
| `queue.worker` | `false` | Run a queue worker inside the web application. |
| `queue.worker_queues` | `default` | Comma-separated queues for the in-app worker. |
| `filesystems.default`, `filesystems.disks.*` | | See [File Storage](filesystem.md). |
| `Logging.LogLevel.*` | | Standard ASP.NET Core log levels. See [Logging](logging.md#configuration). |
| `app.timezone` | UTC | The time zone [scheduled tasks](scheduling.md#timezones) are evaluated in. |
| `app.faker_locale` | `en` | The language of [factory](models-factories.md) fake data. |
| `app.fallback_locale`, `app.lang_path` | | See [Localization](localization.md#configuring-the-locale). |
| `session.store`, `session.lifetime`, `session.cookie` | | See [Session](session.md#configuration). |
| `auth.tokens.expiration` | (none) | Minutes after which [API tokens](api-tokens.md#token-expiration) expire. |
| `services.*` | | Credentials of external services, e.g. [social login](socialite.md#configuration) providers (`config/services.json`). |
| `app.maintenance.driver`, `app.maintenance.store` | `file` | Where the maintenance mode state lives, see below. |

<a name="maintenance-mode"></a>

## Maintenance Mode

While you deploy or migrate, `dotblaze down` answers every request with `503 Service Unavailable` (a simple page, or `{ "message": "Service Unavailable" }` for JSON requests), and `dotblaze up` brings the application back:

```shell
dotblaze down
dotblaze up
```

| Option | |
|---|---|
| `--retry=60` | Send `Retry-After: 60`. |
| `--refresh=15` | Make browsers reload the page every 15 seconds. |
| `--secret=xyz` / `--with-secret` | Visiting `/xyz` (or the generated path the command prints) sets a cookie that lets that browser use the site normally for 12 hours, to check a deployment. |
| `--redirect=/status` | Redirect every request there instead. |
| `--render=errors/503` | Render this Razor view instead of the built-in page; its model is the `MaintenanceOptions`. |
| `--status=503` | Another status code. |

Static files keep working, so a custom page can load its CSS. Keep paths such as health checks or webhooks working in a provider's `Boot` method:

```csharp
Maintenance.Except("/health", "/webhooks/*");
```

The state is the file `storage/framework/down`, so it applies to one server. With several servers, keep it in a shared cache instead, in `config/app.json`:

```json
"maintenance": { "driver": "cache", "store": "redis" }
```

`Maintenance.Down(...)`, `Maintenance.Up()`, and `Maintenance.Active()` do the same from code.

