# Task Scheduling

- [Introduction](#introduction)
- [Complete Example: Schedule a Real Command](#complete-example)
- [Defining Schedules](#defining-schedules)
    - [Scheduling Commands](#scheduling-commands)
    - [Scheduling Queued Jobs](#scheduling-queued-jobs)
    - [Scheduling Closures](#scheduling-closures)
    - [Schedule Frequency Options](#schedule-frequency-options)
    - [Sub-Minute Tasks](#sub-minute-tasks)
    - [Timezones](#timezones)
    - [Conditions](#conditions)
    - [Preventing Task Overlaps](#preventing-task-overlaps)
    - [Running Tasks on One Server](#running-tasks-on-one-server)
    - [Background Tasks](#background-tasks)
    - [Schedule Groups](#schedule-groups)
    - [Pausing the Scheduler](#pausing-the-scheduler)
- [Running the Scheduler](#running-the-scheduler)
    - [Running the Scheduler Locally](#running-the-scheduler-locally)
- [Task Output](#task-output)
- [Task Hooks](#task-hooks)
    - [Pinging URLs](#pinging-urls)

<a name="complete-example"></a>

## Complete Example: Schedule a Real Command

First add the complete [`GreetDemo` command](console.md#complete-example). Inside the template's existing `ConsoleRoutes.Map()` in `routes/console.cs`, add:

```csharp
Schedule.Command("demo:greet Ada --times=1")
    .EveryMinute()
    .Timezone("UTC");
```

The generated `RouteServiceProvider.Boot` already calls `ConsoleRoutes.Map()`. From the application directory:

```shell
dotblaze demo:greet Ada --times=1
dotblaze schedule:list
dotblaze schedule:run
```

Expected: the direct call greets Ada; the schedule list contains `* * * * *`; `schedule:run` invokes the due task. It is a one-shot runner. Use `dotblaze schedule:work` for local continuous execution, or the cron/systemd setup below for deployment.

If the real command must not overlap, configure a shared cache first, then append `.WithoutOverlapping(5)`. A cron-created process cannot reuse another process's memory lock. Use a suitable lock expiry for the command's maximum duration. Explicit `.Timezone("UTC")` also makes list/test output independent of the application's default timezone.

<a name="introduction"></a>

## Introduction

Instead of one cron entry per task, DotBlaze's scheduler lets you define every recurring task in code, like Laravel's. The server needs a single cron entry that runs `schedule:run` every minute (or a `schedule:work` process); the scheduler decides which tasks are due.

Tasks are defined in `routes/console.cs`, which `RouteServiceProvider` calls while the application boots:

```csharp
namespace App.Routes;

public static class ConsoleRoutes
{
    public static void Map()
    {
        Schedule.Command("queue:prune-batches --hours=48").Daily();
        Schedule.Call(() => Cache.Forget("post-stats")).Hourly().Name("refresh-post-stats");
    }
}
```

`dotblaze schedule:list` shows every task with its cron expression and the next time it runs.

<a name="defining-schedules"></a>

## Defining Schedules

<a name="scheduling-commands"></a>

### Scheduling Commands

`Schedule.Command` runs a [console command](console.md) in-process, with its arguments and options:

```csharp
Schedule.Command("emails:send Taylor --force").Daily();
```

A command that returns a non-zero exit code counts as a failure.

<a name="scheduling-queued-jobs"></a>

### Scheduling Queued Jobs

`Schedule.Job` dispatches a [job](queues.md); a queued job is pushed and runs on the worker:

```csharp
Schedule.Job(new Heartbeat()).EveryFiveMinutes();
Schedule.Job(new Heartbeat(), queue: "heartbeats", connection: "redis").EveryFiveMinutes();
```

<a name="scheduling-closures"></a>

### Scheduling Closures

```csharp
Schedule.Call(async () =>
{
    await DB.Table("recent_users").Delete();
}).Daily().Name("clear-recent-users");
```

Facades and models work inside: each run has its own service scope, like a request.

<a name="schedule-frequency-options"></a>

### Schedule Frequency Options

| Method | Runs |
|---|---|
| `Cron("* * * * *")` | On a custom cron expression. |
| `EveryMinute()`, `EveryTwoMinutes()`, `EveryThreeMinutes()`, `EveryFourMinutes()`, `EveryFiveMinutes()`, `EveryTenMinutes()`, `EveryFifteenMinutes()`, `EveryThirtyMinutes()` | Every n minutes. |
| `EverySecond()`, `EveryTwoSeconds()`, `EveryFiveSeconds()`, `EveryTenSeconds()`, `EveryFifteenSeconds()`, `EveryTwentySeconds()`, `EveryThirtySeconds()` | Every n [seconds](#sub-minute-tasks). |
| `Hourly()`, `HourlyAt(17)` | Every hour (at minute 17). |
| `EveryTwoHours()`, `EveryThreeHours()`, `EveryFourHours()`, `EverySixHours()` | Every n hours (optionally at a minute). |
| `Daily()`, `DailyAt("13:00")`, `TwiceDaily(1, 13)` | Every day at midnight, at 13:00, at 1:00 and 13:00. |
| `Weekly()`, `WeeklyOn(DayOfWeek.Monday, "8:00")` | Every Sunday at midnight, every Monday at 8:00. |
| `Monthly()`, `MonthlyOn(4, "15:00")`, `LastDayOfMonth("15:00")` | On the first, the fourth, the last day of the month. |
| `Quarterly()`, `Yearly()` | On the first day of every quarter, of every year. |

Combine them with day constraints and `At`:

```csharp
Schedule.Command("reports:send").Weekdays().At("8:00");
Schedule.Command("backups:run").Days(DayOfWeek.Monday, DayOfWeek.Thursday).At("2:30");
```

`Weekdays()`, `Weekends()`, `Mondays()` ... `Sundays()`, and `Days(...)` limit the days of the week. Cron expressions support `*`, lists, ranges, steps (`*/10`), and `L` for the last day of the month.

<a name="sub-minute-tasks"></a>

### Sub-Minute Tasks

Cron starts the scheduler once per minute. When a due task repeats every few seconds, `schedule:run` keeps running until the minute is over and starts it each time:

```csharp
Schedule.Job(new PollExchangeRates()).EveryTenSeconds();
Schedule.Command("prices:sync").Weekdays().Between("8:00", "17:00").EveryThirtySeconds();
```

Tasks run one after another, so a slow one makes the others skip a turn. Use a queued job or [`RunInBackground()`](#background-tasks) for anything that takes longer than a moment.

A `schedule:run` that is still going after a deploy uses the old code. Add `schedule:interrupt` to the end of your deployment to end it early; the tasks start again in the next minute. It needs a `database` or `redis` [cache](cache.md) store.

<a name="timezones"></a>

### Timezones

Schedules are evaluated in UTC, or in `app.timezone` from `config/App.cs` when it is set. One task can use another zone:

```csharp
Schedule.Command("report:generate").Timezone("Asia/Jakarta").DailyAt("7:00");
```

<a name="conditions"></a>

### Conditions

```csharp
Schedule.Command("emails:send").Daily().When(() => Config.Get<bool>("mail.digest"));
Schedule.Command("emails:send").Daily().Skip(() => DateTime.UtcNow.Day == 1);
Schedule.Command("emails:send").Hourly().Between("7:00", "22:00");
Schedule.Command("emails:send").Hourly().UnlessBetween("23:00", "4:00");
Schedule.Command("emails:send").Daily().Environments("Production");
```

`When` and `Skip` also accept async conditions. `Between` windows may cross midnight.

<a name="preventing-task-overlaps"></a>

### Preventing Task Overlaps

`WithoutOverlapping()` skips a run while the previous one is still going. It is a [cache lock](cache.md#atomic-locks) that expires after 24 hours (or `WithoutOverlapping(minutes)`) in case a run never finishes:

```csharp
Schedule.Command("emails:send").EveryMinute().WithoutOverlapping();
```

Separate `schedule:run` processes do not share the memory cache, even on one machine. Select a shared database or Redis cache store before relying on this lock. Use the same store, task name, and expiration on every scheduler process.

<a name="running-tasks-on-one-server"></a>

### Running Tasks on One Server

When several servers run `schedule:run`, `OnOneServer()` lets only the first one run the task for each due time. Use a shared cache store (`redis`) for it:

```csharp
Schedule.Command("report:generate").Daily().OnOneServer();
```

A closure needs a `Name(...)` to use `WithoutOverlapping` or `OnOneServer`; it identifies the lock.

<a name="background-tasks"></a>

### Background Tasks

Tasks due at the same time run one after another. `RunInBackground()` starts a long task without making the next one wait; `schedule:run` still waits for it before exiting:

```csharp
Schedule.Command("analytics:report").Daily().RunInBackground();
```

<a name="schedule-groups"></a>

### Schedule Groups

Give several tasks the same settings with `Schedule.Group`. A task can override them, and groups can be nested:

```csharp
Schedule.Group(e => e.DailyAt("2:00").OnOneServer().Timezone("Asia/Jakarta"), () =>
{
    Schedule.Command("reports:build");
    Schedule.Command("reports:send").At("7:00");
});
```

<a name="pausing-the-scheduler"></a>

### Pausing the Scheduler

`schedule:pause` stops every task from starting until you run `schedule:continue`. Tasks marked `EvenWhenPaused()` still run:

```csharp
Schedule.Command("health:check").EveryMinute().EvenWhenPaused();
```

The state is kept in the default cache store, which must be `database` or `redis`; clearing the cache resumes the scheduler. Runs that were missed are not made up for.

<a name="running-the-scheduler"></a>

## Running the Scheduler

Add one cron entry on the server that runs `schedule:run` every minute, from the app's directory:

```shell
* * * * * cd /var/www/app && dotnet App.dll schedule:run >> /dev/null 2>&1
```

Where cron is not available (containers), run `schedule:work` as a long-running process instead, under the same supervisor as your [queue workers](queues.md#supervisor-configuration). It wakes up at the start of every minute and runs the due tasks, also when tasks of an earlier minute are still going.

A failing task is logged and does not stop the other tasks.

<a name="running-the-scheduler-locally"></a>

### Running the Scheduler Locally

```shell
dotblaze schedule:work
```

`dotblaze schedule:test <number or name>` runs one task right away, whether or not it is due.

<a name="task-output"></a>

## Task Output

Keep what a scheduled command prints:

```csharp
Schedule.Command("reports:build").Daily()
    .SendOutputTo("storage/logs/report.log")        // replaced on every run
    .AppendOutputTo("storage/logs/reports.log")
    .EmailOutputTo("ops@example.com", onlyIfNotEmpty: true)
    .EmailOutputOnFailure("oncall@example.com");
```

Relative paths start at the application's folder. Jobs and closures have no output, so these methods throw for them. Output that cannot be written or mailed is reported as an error; the task itself does not fail.

<a name="task-hooks"></a>

## Task Hooks

```csharp
Schedule.Command("emails:send").Daily()
    .Before(async () => { /* the task is about to run */ })
    .After(async () => { /* the task ran, whatever the outcome */ })
    .OnSuccess(async () => { ... })
    .OnFailure(async exception => await Notification.Route("mail", "ops@example.com").Notify(new TaskFailed { Error = exception.Message }));
```

<a name="pinging-urls"></a>

### Pinging URLs

Tell a monitoring service, such as Healthchecks or Oh Dear, that a task ran:

```csharp
Schedule.Command("backup:run").Daily()
    .PingBefore("https://hc.example.com/ping/123/start")
    .PingOnSuccess("https://hc.example.com/ping/123")
    .PingOnFailure("https://hc.example.com/ping/123/fail");
```

`ThenPing(url)` requests the URL whatever the outcome. These are `GET` requests with a 10-second timeout; one that fails is logged and does not affect the task.
