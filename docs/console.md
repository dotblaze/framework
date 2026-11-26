# Console Commands

- [Introduction](#introduction)
    - [Running Commands](#running-commands)
    - [Passing Options](#passing-options)
- [Available Commands](#available-commands)
    - [Database Commands](#database-commands)
    - [Queue Commands](#queue-commands)
    - [Route Commands](#route-commands)
- [How Commands Run](#how-commands-run)
    - [Exit Codes](#exit-codes)
- [Not Yet Available](#not-yet-available)

<a name="introduction"></a>

## Introduction

Laravel ships with Artisan, a command line interface that runs inside your application. DotBlaze takes the same approach: the commands are built into the application, and you run them by passing the command name to your app.

<a name="running-commands"></a>

### Running Commands

From the project directory, put the command after `--`, so `dotnet run` passes it to your application:

```shell
dotnet run -- list
dotnet run -- migrate
```

A published application takes the command as its first argument:

```shell
dotnet Blog.dll migrate
```

Use `list` to see every available command:

```shell
dotnet run -- list
```

<a name="passing-options"></a>

### Passing Options

Options use the `--name=value` form; an option without a value is a flag. Other arguments are positional:

```shell
dotnet run -- queue:work --queue=emails,default --sleep=5
dotnet run -- migrate:fresh --seed
dotnet run -- queue:retry 12
```

<a name="available-commands"></a>

## Available Commands

<a name="database-commands"></a>

### Database Commands

| Command | Description |
|---|---|
| `migrate` | Run pending migrations. `--seed` runs `DatabaseSeeder` afterwards; `--seeder=Name` picks another seeder. |
| `migrate:rollback` | Roll back the last batch of migrations. |
| `migrate:reset` | Roll back all migrations. |
| `migrate:fresh` | Drop all tables on the default connection and run all migrations again. Accepts `--seed` and `--seeder=Name`. |
| `migrate:status` | Show which migrations have run, and in which batch. |
| `db:seed` | Run `DatabaseSeeder`, or another seeder with `--class=Name`. |
| `db:check` | Compare your models with the database schema and list the differences. |

> [!NOTE]
> To choose a seeder, `db:seed` uses `--class=Name`, while `migrate --seed` and `migrate:fresh --seed` use `--seeder=Name`. This is intentional and the same as in Laravel.

See [Migrations](migrations.md) and [Seeding](seeding.md).

<a name="queue-commands"></a>

### Queue Commands

| Command | Description |
|---|---|
| `queue:work` | Process jobs until stopped. Options: `--queue=a,b` (queues in priority order, default `default`), `--connection=name`, `--sleep=3` (seconds to wait when the queues are empty), `--stop-when-empty`. |
| `queue:failed` | List failed jobs. |
| `queue:retry <id\|all>` | Push one failed job, or all of them, back onto the connection each failed on. A missing or invalid id prints the usage line and exits with `1`. |
| `queue:flush` | Delete all failed jobs. |

`queue:work` checks the queues in the order given and always drains the first one before moving to the next. Pressing Ctrl+C (`SIGINT`) or sending `SIGTERM` lets the current job finish before the worker stops. In production, run workers under a process supervisor; see [Deployment](deployment.md#running-queue-workers) and [Queues](queues.md).

<a name="route-commands"></a>

### Route Commands

| Command | Description |
|---|---|
| `route:list` | List all registered routes with their HTTP methods, URI, name, controller action, and middleware. |

<a name="how-commands-run"></a>

## How Commands Run

When the first argument is a command name, `Application.Create` builds the application exactly as it does for the web server: `.env` and `config/*.json` are loaded, and every [provider](providers.md) runs `Register` and `Boot`. Then, instead of starting the web server, the command runs inside its own service scope, so facades and models work as usual. Command options are not added to the application's configuration.

Because the web host is not started for a command, hosted services do not run. In particular, the in-app queue worker (`queue.worker: true`) never runs during a command.

> [!NOTE]
> Any first argument that is not an option (`--x` or `x=y`) is treated as a command. An unknown one, such as a misspelled `dotnet run -- migrat`, prints `Unknown command 'migrat'. Run `dotnet run -- list` ...` and exits with `1` instead of starting the web server.

<a name="exit-codes"></a>

### Exit Codes

Commands exit with code `0` on success. Some commands use other codes, which is useful in scripts and CI:

- `db:check` exits with `1` when the schema does not match the models.
- `queue:work` exits with `1` when a job ignores its timeout, so a process supervisor can start a fresh worker.
- An unhandled exception (for example a failing migration) ends the command with a non-zero code.

<a name="not-yet-available"></a>

## Not Yet Available

The following are planned for Phase 6 of the [roadmap](roadmap.md):

- A `dotblaze` command line tool (installed as a `dotnet tool`) that forwards to `dotnet run --`, so you can type `dotblaze migrate` like `php artisan migrate`.
- `make:*` generators: `make:controller`, `make:model`, `make:migration`, `make:job`, `make:auth`, and others.
- Application-defined commands, discovered automatically from `app/Console/Commands`.

There is also no task scheduler (Laravel's `schedule:run`) and no interactive shell like Tinker yet. Until application commands exist, you can run one-off code in a seeder and execute it with `db:seed --class=Name`.
