# Console Commands

- [Introduction](#introduction)
- [Complete Example: A Validating Command](#complete-example)
    - [The dotblaze Tool](#the-dotblaze-tool)
    - [Running Commands](#running-commands)
    - [Passing Options](#passing-options)
- [Tinker (REPL)](#tinker)
- [Available Commands](#available-commands)
    - [Database Commands](#database-commands)
    - [Queue Commands](#queue-commands)
    - [Route Commands](#route-commands)
- [Generating Code](#generating-code)
    - [Authentication Scaffolding](#authentication-scaffolding)
- [Writing Commands](#writing-commands)
    - [Closure Commands](#closure-commands)
    - [Defining Input](#defining-input)
    - [Reading Input](#reading-input)
    - [Writing Output](#writing-output)
    - [Long-Running Commands](#long-running-commands)
    - [Calling Other Commands](#calling-other-commands)
- [How Commands Run](#how-commands-run)
    - [Exit Codes](#exit-codes)
- [Prompts, tables and progress](#prompts)
- [Diagnosing an application](#doctor)

<a name="complete-example"></a>

## Complete Example: A Validating Command

Add this file to a [Blog application](examples.md#sample-conventions):

```csharp
// app/Commands/GreetDemo.cs
using DotBlaze;

namespace Blog.Commands;

public class GreetDemo : Command
{
    public override string Signature => "demo:greet {name} {--times=1}";
    public override string Description => "Print a greeting one to five times.";
    public override Task<int> Handle()
    {
        if (!int.TryParse(Option("times"), out var count) || count is < 1 or > 5)
        {
            Error("--times must be between 1 and 5.");
            return Task.FromResult(1);
        }
        for (var index = 0; index < count; index++)
            Line($"Hello, {Argument("name")}.");
        return Task.FromResult(0);
    }
}
```

Run `dotblaze demo:greet Ada --times=2`: two `Hello, Ada.` lines and exit code 0. `--times=abc` returns 1 with the validation message. `dotblaze demo:greet --help` shows usage. Runtime fallback: `dotnet run -- demo:greet Ada`; `make:*` generators themselves belong to the CLI rather than the application's runtime command registry.

<a name="introduction"></a>

## Introduction

Laravel ships with Artisan, a command line interface that runs inside your application. DotBlaze takes the same approach: the commands are built into the application, and you run them by passing the command name to your app, either directly or through the `dotblaze` tool.

<a name="the-dotblaze-tool"></a>

### The dotblaze Tool

`dotblaze` is a `dotnet tool` (see [Installation](installation.md#installing-the-template) for how to install it). Run it anywhere inside your application folder; it finds the nearest `.csproj` that references DotBlaze by searching upward from the current directory.

| Command | What it does |
|---|---|
| `dotblaze new Blog` | Creates a new application (runs `dotnet new dotblaze-app -n Blog -o Blog`). |
| `dotblaze serve` | Runs the web server (`dotnet run`). Extra arguments go to `dotnet run`. |
| `dotblaze serve --watch` | Watches files and rebuilds/restarts (`dotnet watch --no-hot-reload --project <app.csproj> run`), including Blade changes. Remaining arguments are forwarded after `run`; arguments after `--` belong to the app. See [Hot Reload](installation.md#hot-reload). |
| `dotblaze make:...` | Generates code, see [Generating Code](#generating-code). Built-in generators run in the tool. Package-owned generators, such as `make:panel` and `make:panel-resource`, run in the application and may build it. |
| `dotblaze <command>` | Anything else runs in your application: `dotblaze migrate` is `dotnet run -- migrate`. |

<a name="running-commands"></a>

### Running Commands

With the tool:

```shell
dotblaze list
dotblaze migrate
```

Without it, put the command after `--`, so `dotnet run` passes it to your application:

```shell
dotnet run -- list
dotnet run -- migrate
```

A published application takes the command as its first argument:

```shell
dotnet Blog.dll migrate
```

`list` shows every command: the built-in ones, your own, and (through the tool) the generators. `--help` after a command name shows its arguments and options:

```shell
dotblaze queue:work --help
```

<a name="passing-options"></a>

### Passing Options

Options use the `--name=value` or `--name value` form; an option without a value is a flag. Other arguments are positional:

```shell
dotblaze queue:work --queue=emails,default --sleep=5
dotblaze migrate:fresh --seed
dotblaze queue:retry 12
```

Unknown options, missing arguments, and extra arguments print the usage and exit with `1`.

<a name="tinker"></a>

## Tinker (REPL)

Tinker is an interactive C# console with your application loaded, like `php artisan tinker`. You can use your models, facades, and services in it. It ships as a separate package, because it brings the C# compiler (Roslyn) with it:

```bash
dotnet add package DotBlaze.Tinker
```

```bash
dotblaze tinker
```

```text
> await Post.Query().Count()
= 18
> var user = await User.Find(1);
> user.Email
= "ada@example.com"
> if (user is not null) {
*   Console.WriteLine(user.Name);
* }
Ada
> exit
```

How Tinker works:

- An expression without a semicolon prints its value. Strings are shown quoted, and models and collections as JSON, with hidden attributes left out.
- A statement or declaration ending in `;` prints nothing. Its variables, methods, classes, and `using` directives stay available for the rest of the session.
- `await` works at the top level.
- Code that is not finished yet, such as an open `{`, continues on the next line, shown as `*`.
- An error prints the compiler message or the exception, and the session keeps its state.

The namespaces `System`, `System.Linq`, `System.Collections.Generic`, `System.Threading.Tasks`, `System.Text`, and `DotBlaze` are imported, plus every namespace of your application and its [packages](packages.md). A type such as `Post` therefore needs no `using`.

The code runs in one service scope for the whole session, like a command does. Saving models, sending mail, and dispatching jobs all happen for real, in the database the configuration points at.

To run code without the prompt, pass it with `--execute`, or pipe it in. The exit code is 1 if the code failed:

```bash
dotblaze tinker --execute="await User.Query().Count()"
```

```bash
echo 'await Cache.Forget("post-stats")' | dotblaze tinker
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
| `queue:work` | Process jobs until stopped. Options: `--queue=a,b` (queues in priority order, default `default`), `--connection=name`, `--sleep=3` (seconds to wait when the queues are empty), `--stop-when-empty`, `--memory=MB`, `--max-jobs=N`, `--max-time=seconds` (exit after a limit; memory exits with `12`), and `--tries`, `--backoff`, `--timeout` (defaults for jobs that set none). |
| `queue:manager` | Run and balance many `queue:work` processes from `queue.manager` in `config/Queue.cs`, like Horizon. See [The Queue Manager](queues.md#the-queue-manager). |
| `queue:manager:status` | Show the running queue managers, their workers, and waiting jobs. |
| `queue:manager:terminate` | Stop the queue managers after their workers finish the current job (run after a deploy). |
| `queue:failed` | List failed jobs. |
| `queue:retry <id\|all>` | Push one failed job, or all of them, back onto the connection each failed on. A missing or invalid id prints the usage and exits with `1`. |
| `queue:forget <id>` | Delete one failed job. |
| `queue:flush` | Delete all failed jobs. |
| `queue:restart` | Stop every `queue:work` process after its current job, for a [deploy](queues.md#restarting-workers). |
| `queue:pause <queue>`, `queue:continue <queue>` | [Pause and resume](queues.md#pausing-queues) a queue, or all of them with `--all`. |
| `queue:clear [connection]` | Delete every job from a queue (`--queue=name`). |
| `queue:monitor <queues>` | Show queue sizes and dispatch `QueueBusy` for long ones (`--max=1000`). |
| `queue:prune-batches` | Delete finished [batches](queues.md#job-batching) older than `--hours=24`; `--unfinished=72` also deletes unfinished ones older than that. |

The dashboard packages add their own commands:

| Command | Description |
|---|---|
| `horizon:clear` | Delete the jobs recorded by [Horizon](horizon.md). |
| `telescope:prune` | Delete [Telescope](telescope.md) entries older than `--hours=24`. |
| `telescope:clear` | Delete every Telescope entry. |
| `pulse:check` | Record this server's CPU, memory, and disk usage for [Pulse](pulse.md) until stopped (`--once` for one reading). |
| `pulse:clear` | Delete everything Pulse recorded. |

`queue:work` checks the queues in the order given and always drains the first one before moving to the next. Pressing Ctrl+C (`SIGINT`) or sending `SIGTERM` lets the current job finish before the worker stops. In production, run workers under a process supervisor; see [Deployment](deployment.md#running-queue-workers) and [Queues](queues.md).

<a name="schedule-commands"></a>

### Schedule Commands

| Command | Description |
|---|---|
| `schedule:run` | Run the [scheduled tasks](scheduling.md) that are due. Call it every minute from cron. |
| `schedule:work` | Run the scheduler every minute until stopped (instead of a cron entry). |
| `schedule:list` | List the scheduled tasks, their cron expressions, and when each runs next. |
| `schedule:test <task>` | Run one task now, by its number in `schedule:list` or its name. |
| `schedule:pause`, `schedule:continue` | [Pause and resume](scheduling.md#pausing-the-scheduler) every scheduled task. |
| `schedule:interrupt` | End [sub-minute tasks](scheduling.md#sub-minute-tasks) for the current minute, after a deploy. |

<a name="auth-commands"></a>

### Auth Commands

| Command | Description |
|---|---|
| `tokens:prune-expired` | Delete [API tokens](api-tokens.md#token-expiration) that expired more than `--hours=24` ago. |
| `model:prune` | Delete the rows that [prunable models](models.md#pruning-models) no longer need. |

<a name="maintenance-commands"></a>

### Maintenance Commands

| Command | Description |
|---|---|
| `down` | Put the application into [maintenance mode](configuration.md#maintenance-mode). Options: `--secret=`, `--with-secret`, `--retry=`, `--refresh=`, `--redirect=`, `--render=`, `--status=503`. |
| `up` | Bring it back up. |

<a name="route-commands"></a>

### Route Commands

| Command | Description |
|---|---|
| `key:generate` | Write a new `APP_KEY` to `.env` (from `.env.example` if there is no `.env` yet). Refuses to replace a key without `--force`; `--show` only prints a key. See [Encryption](encryption.md#configuration). |
| `route:list` | List all registered routes with their HTTP methods, URI, name, controller action, and middleware. |
| `wayfinder:generate` | Write a [TypeScript function](wayfinder.md) for each route. |
| `boost:install`, `boost:update` | Set up [coding agents](boost.md), with DotBlaze.Boost installed. |

<a name="cache-commands"></a>

### Cache Commands

| Command | Description |
|---|---|
| `cache:clear [store]` | Flush a [cache](cache.md) store (default: `cache.default`). |

<a name="generating-code"></a>

## Generating Code

The `make:*` generators write a new file into the conventional folder, with the namespace taken from your project (its `<RootNamespace>`, or the `.csproj` file name). A name with slashes creates subfolders and namespaces: `dotblaze make:controller Admin/DashboardController` writes `app/Http/Controllers/Admin/DashboardController.cs` in namespace `Blog.Controllers.Admin`.

Generators never overwrite an existing file unless you pass `--force` (`-f`).

Core generators run in the CLI. Package-specific generators are discovered from installed packages and forwarded to the application, so they require a buildable app. `make:agent`, `make:agent-middleware`, and `make:tool` only appear and work after installing `DotBlaze.AI`. The same rule applies to third-party generators; package authors use [GeneratorCommand](packages.md#commands), not a hard-coded CLI entry.

| Command | Creates | Options |
|---|---|---|
| `make:controller Name` | `app/Http/Controllers` | `--resource` (`-r`): the seven [resource actions](controllers.md); `--model=Post`: actions take a `Post` (inferred from `PostController` when `app/Models/Post.cs` exists). |
| `make:factory Name` | `database/factories` | `--model=Post` (inferred from the name otherwise). |
| `make:model Name` | `app/Models` | `--factory`: also a factory. `--migration` (`-m`): also a `create_<table>_table` migration. |
| `make:migration name` | `database/migrations` | `--create=table`, `--table=table`. See [Migrations](migrations.md#generating-migrations). |
| `make:seeder Name` | `database/seeders` | |
| `make:request Name` | `app/Http/Requests` | |
| `make:middleware Name` | `app/Http/Middleware` | `--parameters`: implements `IParameterizedRouteMiddleware` (`role:admin,editor`). |
| `make:provider Name` | `app/Providers` | |
| `make:agent Name [--structured]` | `app/Ai/Agents` | Named agent; requires the optional [AI SDK](ai-sdk.md) package. `--structured` adds a result record and a typed `Ask` method. |
| `make:agent-middleware Name` | `app/Ai/Middleware` | A `DelegatingChatClient` to return from an agent's `Middleware()`. |
| `make:tool Name` | `app/Ai/Tools` | Described function handler for registration with `AIFunctionFactory.Create`. |
| `make:job Name` | `app/Jobs` | `--sync`: not queued (no `IShouldQueue`). |
| `make:event Name` | `app/Events` | |
| `make:listener Name` | `app/Listeners` | `--event=Name` (required), `--queued`. |
| `make:live Name [--inline\|--sfc]` | `app/Live` + `resources/views/live` | The class and its view; adds `@using <App>.LiveComponents` to `_ViewImports.blade.html`. `--inline` writes only a class with an inline template; `--sfc` writes only a [single file component](live-essentials-components.md#single-file). See [Live Components](live.md). |
| `make:mail Name` | `app/Mail` | `--queued`: implements `IShouldQueue`. See [Mail](mail.md). |
| `make:notification Name` | `app/Notifications` | `--sync`: not queued. See [Notifications](notifications.md). |
| `make:policy Name` | `app/Policies` | `--model=Post`: the model (inferred from `PostPolicy`). See [Authorization](authorization.md). |
| `make:command Name` | `app/Commands` | `--command=app:name`: the command name; by default `SendEmailsCommand` becomes `app:send-emails`. |
| `make:test Name` | `../<App>.Tests` | `--unit`: a plain test that does not start the application. Creates the [test project](testing.md#creating-a-test-project) if there is none next to the application. |
| `make:observer Name` | `app/Observers` | `--model=Post`: the model (inferred from `PostObserver`). See [Observers](models.md#observers). |
| `make:resource Name` | `app/Http/Resources` | `--model=Post`: the model (inferred from `PostResource`); `--json-api`: a [JSON:API resource](json-api.md). The fields of a model that an [API](operations.md) returns. |
| `make:rule Name` | `app/Rules` | A [validation](validation.md) rule: `r.Field(x => x.Title).Uppercase()`. |
| `make:cast Name` | `app/Casts` | A [value converter](models-mutators.md#value-converter-casts); `--set`: an `ISetCast`. |
| `make:exception Name` | `app/Exceptions` | `--render`: makes its own response; `--report`: reports itself. See [Error Handling](errors.md). |
| `make:job-middleware Name` | `app/Jobs/Middleware` | See [Job Middleware](queues.md#job-middleware). |
| `make:view Name` | `resources/views` | `make:view posts/Index` writes `posts/Index.blade.html`. |
| `make:component Name` | `resources/views/components` | `Forms/TextInput` becomes `<x-forms.text-input>`. See [Components](views.md#components). |
| `make:enum Name` | `app/Enums` | |
| `make:class Name`, `make:interface Name` | `app` | `Services/PaymentGateway` writes `app/Services/PaymentGateway.cs`. |
| `make:auth` | Login, registration, password reset, email verification | See below. |

Requests are put in the `Blog.Requests` namespace and controllers in `Blog.Controllers` (not `Blog.Http.*`), so that a namespace named `Http` does not hide the `Http` facade. For the same reason exceptions are in `Blog.Errors`.

<a name="authentication-scaffolding"></a>

### Authentication Scaffolding

`dotblaze make:auth` adds the authentication code from the sample blog, which is covered by its tests: login (with "remember me" and [login throttling](rate-limiting.md#throttling-logins)), registration, logout, [password reset](passwords.md), and [email verification](verification.md):

- `app/Http/Controllers/AuthController.cs`, `PasswordResetController.cs`, and `EmailVerificationController.cs`
- `app/Http/Requests/LoginRequest.cs`, `RegisterRequest.cs`, `ForgotPasswordRequest.cs`, and `ResetPasswordRequest.cs`
- `SocialiteController.cs`, with the `SocialAccount` model and `CreateSocialAccountsTable` migration for [social login](socialite.md); run `dotblaze migrate` afterwards
- `resources/views/auth/Login.blade.html`, `Register.blade.html`, `ForgotPassword.blade.html`, `ResetPassword.blade.html`, `VerifyEmail.blade.html`, `ConfirmPassword.blade.html`, `TwoFactorChallenge.blade.html`, and the `_Field.blade.html` partial ([Blade views](blade.md))
- `routes/auth.cs`, whose `AuthRoutes.Map()` is added after `Web.Map()` in `RouteServiceProvider`

The template's `User` model and migrations already have what these need (`RememberToken`, `EmailVerifiedAt`, the `password_reset_tokens` table). Reset and verification links are emailed, so configure [mail](mail.md#configuration) and `APP_URL`.

If any of these files already exists, nothing is written unless you pass `--force`. Your layout is not changed; the command prints the snippet for the login, register, and logout links. After logging in, users go to `/` (the `Home` constant in `AuthController`). See [Authentication](authentication.md).

<a name="writing-commands"></a>

## Writing Commands

Generate a command with `dotblaze make:command SendEmailsCommand`. Any non-abstract class in your application that extends `DotBlaze.Command` is discovered automatically:

```csharp
namespace Blog.Commands;

public class SendEmailsCommand(IQueue queue) : Command
{
    public override string Signature => "mail:send {user : The user id} {--queue=default}";
    public override string Description => "Send the welcome email to a user";

    public override async Task<int> Handle()
    {
        var user = await User.Find(long.Parse(Argument("user")!));
        if (user is null)
        {
            Error("User not found.");
            return 1;
        }

        await queue.Push(new SendWelcomeEmail { User = user }, Option("queue"));
        Info($"Queued the email for {user.Email}.");
        return 0;
    }
}
```

The constructor may take services from dependency injection. Facades and models work inside `Handle`, as in a controller. `Handle` returns the exit code: `0` for success. Two commands with the same name stop the application at startup with an error naming both classes.

<a name="closure-commands"></a>

### Closure Commands

A small command does not need a class. Define it with a closure in `routes/console.cs`, like Laravel's `Artisan::command()`. The application template includes this one, so `dotblaze inspire` works in a new app:

```csharp
public static class ConsoleRoutes
{
    public static void Map()
    {
        Artisan.Command("inspire", (ClosureCommand command) =>
        {
            command.Comment(Inspiring.Quote());
        }).Purpose("Display an inspiring quote");
    }
}
```

The signature has the same [syntax](#defining-input) as a class command's, and `.Purpose(...)` is the description `dotblaze list` and `--help` show. The closure's parameters are filled by type and name:

| Parameter | Value |
|---|---|
| `ClosureCommand` | The running command, Laravel's `$this`: `Argument`, `Option`, `Flag`, `Line`, `Info`, `Comment`, `Error`, `Call`, `Out`, `Stopping`. |
| Named like an argument or option | Its value, converted to the parameter's type (`string`, numbers, `bool`, enums, and their nullable forms). `--dry-run` fills `dryRun`; a flag fills a `bool`. |
| `CancellationToken` | Cancelled on Ctrl+C or `SIGTERM`, like [`Stopping`](#long-running-commands). |
| Any other type | A service from dependency injection. |

```csharp
Artisan.Command("posts:count {--user= : Only this user's posts}", async (ClosureCommand command, long? user) =>
{
    var query = Post.Query();
    if (user is { } id) query = query.Where(p => p.UserId == id);
    command.Info($"{await query.Count()} posts");
}).Purpose("Count the posts");

Artisan.Command("mail:send {user} {--queue=default}", async (ClosureCommand command, long user, string queue, IQueue jobs) =>
{
    await jobs.Push(new SendWelcomeEmail { User = await User.FindOrFail(user) }, queue);
    return 0;
});
```

The closure may return nothing (exit code `0`), an `int` exit code, a `Task`, or a `Task<int>`. A value that cannot be converted, such as `--user=abc` for a `long?`, prints the error and the usage and exits with `1`. A closure command with the same name as a class command, or as another closure command, stops the command with an error naming both.

`routes/console.cs` runs in `RouteServiceProvider.Boot`, so closure commands are registered before any command runs, and the [scheduler](scheduling.md) can run them with `Schedule.Command("inspire")`.

<a name="defining-input"></a>

### Defining Input

The signature uses Laravel's syntax: the command name, then each argument and option in braces.

| Syntax | Meaning |
|---|---|
| `{user}` | Required argument. |
| `{user?}` | Optional argument. |
| `{user=1}` | Optional argument with a default. |
| `{--force}` | Boolean option (flag). |
| `{--queue=}` | Option that takes a value. |
| `{--queue=default}` | Option with a default value. |
| `{--F\|force}` | Adds the shortcut `-F`. |
| `{user : The user id}` | A description, shown by `--help`. |

Arrays (`{user*}`) are not supported.

<a name="reading-input"></a>

### Reading Input

`Argument("user")` and `Option("queue")` return the value as a string, the default when it was not passed, or `null`. `Flag("force")` returns whether a boolean option was passed.

<a name="writing-output"></a>

### Writing Output

`Line(text)` and `Info(text)` write to standard output, `Error(text)` to standard error. There are no colors, tables, or prompts yet.

<a name="long-running-commands"></a>

### Long-Running Commands

The `Stopping` token is cancelled on Ctrl+C or `SIGTERM`. Pass it to async calls, or check it in a loop, so the command can stop cleanly:

```csharp
foreach (var user in await User.All())
{
    if (Stopping.IsCancellationRequested) return 1;
    await SendReport(user);
}
```

<a name="calling-other-commands"></a>

### Calling Other Commands

`Call(commandLine)` runs another command in-process, like Laravel's `$this->call()`, and returns its exit code; its output goes to this command's output:

```csharp
await Call("cache:clear redis");
await Call("migrate");
```

The [scheduler](scheduling.md) runs `Schedule.Command(...)` tasks the same way.

From controllers or services, use the `Artisan` facade:

```csharp
using var output = new StringWriter();
var exitCode = await Artisan.Call("route:list", output);
var text = output.ToString();
```

`Artisan.Call` also accepts a string array of command arguments, a separate error writer, and a cancellation token. It returns the command's exit code, preserves command validation and exception behavior, and uses a fresh service scope with a copy of the caller's [context](context.md).

<a name="how-commands-run"></a>

## How Commands Run

When the first argument is a command name, `Application.Create` builds the application exactly as it does for the web server: `.env` and the `config/*.cs` classes are loaded, and every [provider](providers.md) runs `Register` and `Boot`. Then, instead of starting the web server, the command runs inside its own service scope, so facades and models work as usual. Command options are not added to the application's configuration.

Because the web host is not started for a command, hosted services do not run. In particular, the in-app queue worker (`queue.worker: true`) never runs during a command.

The `dotblaze` tool forwards a command with `dotnet run --project <your.csproj> -- <command>`, so it builds your application first if needed. Build errors are shown and the command does not run.

> [!NOTE]
> Any first argument that is not an option (`--x` or `x=y`) is treated as a command. An unknown one, such as a misspelled `dotblaze migrat`, prints `Unknown command 'migrat'.` and exits with `1` instead of starting the web server.

<a name="exit-codes"></a>

### Exit Codes

Commands exit with code `0` on success. Some commands use other codes, which is useful in scripts and CI:

- `db:check` exits with `1` when the schema does not match the models.
- `queue:work` exits with `1` when a job ignores its timeout, so a process supervisor can start a fresh worker.
- Bad input (unknown command or option, missing argument) exits with `1`.
- An unhandled exception (for example a failing migration) ends the command with a non-zero code.

The `dotblaze` tool returns the exit code of the command it forwarded.

<a name="prompts"></a>

## Prompts, tables and progress

Inside a command's `Handle` method, await `Ask`, `Select` and `Confirm`. In closure commands call the same methods through `command.IO`. This example writes only to the command's output.

```csharp
// app/Console/PreviewCommand.cs
using DotBlaze;

public sealed class PreviewCommand : Command
{
    public override string Signature => "demo:preview";

    public override async Task<int> Handle()
    {
        var name = await Ask("Name", "Ada", text => text.Length <= 40);
        var mode = await Select("Format", "short", "full");
        if (!await Confirm("Show preview?")) return 0;
        Table(["Name", "Format"], [[name, mode]]);
        using var progress = Progress("Preview", 1);
        progress.Advance();
        progress.Complete();
        return 0;
    }
}
```

Run `dotblaze demo:preview`, press Enter, then enter `1` and `y`. Expect a row with Ada and short, followed by a completed progress bar. Omit the total to report a count. Disposing without calling Complete writes a stopped message.

With `--no-interaction`, redirected input or `CI=true`, Ask uses a valid supplied default, Confirm declines, and prompts requiring input exit with code 1. Redirected output uses plain lines. Test scripts can construct a `CommandConsole` with a StringReader and StringWriter. See the [console tests](../tests/DotBlaze.Tests/CommandConsoleTest.cs).

<a name="doctor"></a>

## Diagnosing an application

Run `dotblaze doctor` in an app folder. Add `--json` for a versioned report whose checks contain name, status and advice. Exit code 0 means all executed checks passed. Code 1 indicates a failed check. A skipped check has no effect on the exit code.

Doctor inspects the SDK, direct package version alignment, APP_KEY presence, storage permissions and build output. It cannot determine versions supplied through project references or central properties. An application without a frontend skips the asset check.

Database inspection is opt-in. Build the app first and run `dotblaze doctor --connect --json`. This starts the prebuilt application with `doctor:database`, which reads migration history without creating a missing migrations table or running migrations. Run it only in a trusted project because provider boot code executes. The report omits child process output and configuration values.
