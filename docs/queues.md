# Queues

- [Introduction](#introduction)
    - [Connections vs. Queues](#connections-vs-queues)
    - [Driver Notes and Prerequisites](#driver-prerequisites)
- [Creating Jobs](#creating-jobs)
    - [Class Structure](#class-structure)
    - [Models in Job Payloads](#models-in-job-payloads)
    - [Using Services](#using-services)
- [Dispatching Jobs](#dispatching-jobs)
    - [Delayed Dispatching](#delayed-dispatching)
    - [Customizing the Queue and Connection](#customizing-the-queue-and-connection)
    - [Jobs That Run Immediately](#jobs-that-run-immediately)
    - [Max Attempts and Backoff](#max-attempts-and-backoff)
    - [Timeouts](#timeouts)
- [Running the Queue Worker](#running-the-queue-worker)
    - [The `queue:work` Command](#the-queue-work-command)
    - [Queue Priorities](#queue-priorities)
    - [Running the Worker Inside the Web App](#running-the-worker-inside-the-web-app)
    - [Job Expiration](#job-expiration)
    - [Supervisor Configuration](#supervisor-configuration)
- [Dealing With Failed Jobs](#dealing-with-failed-jobs)
    - [Cleaning Up After Failed Jobs](#cleaning-up-after-failed-jobs)
    - [Retrying Failed Jobs](#retrying-failed-jobs)
- [Testing](#testing)
- [Not Yet Available](#not-yet-available)

<a name="introduction"></a>

## Introduction

Queues move slow work, such as sending email or calling an external API, out of the HTTP request. DotBlaze has its own queue engine, modelled on Laravel's: jobs are serialized to JSON, stored by a queue driver, and run by a worker process.

The configuration lives in `config/queue.json`:

```json
{
  "default": "database",
  "worker": false,
  "connections": {
    "sync": { "driver": "sync" },
    "database": { "driver": "database", "queue": "default", "retry_after": 90 },
    "redis": { "driver": "redis", "connection": "default", "queue": "default", "retry_after": 90 }
  }
}
```

| Key | Description |
|---|---|
| `default` | The queue connection used when none is given. Defaults to `sync`. |
| `worker` | `true` runs a worker inside the web app, see [below](#running-the-worker-inside-the-web-app). |
| `worker_queues` | Comma-separated queues for that in-app worker. Defaults to `default`. |
| `connections.*.driver` | `sync`, `database`, or `redis` (package `DotBlaze.Redis`, see [Redis](redis.md#queues)). Defaults to the connection name. |
| `connections.*.queue` | The queue jobs go to when none is given. Defaults to `default`. |
| `connections.*.retry_after` | Seconds after which a reserved job counts as abandoned and is handed out again. Defaults to `90`. |
| `connections.*.connection` | `database`: the [database connection](database.md#configuration) holding the `jobs` table (default: the default connection). `redis`: the [Redis connection](redis.md#configuration) (default: `default`). |

<a name="connections-vs-queues"></a>

### Connections vs. Queues

As in Laravel, a *connection* is a backend (`sync`, `database`), and a *queue* is a named list of jobs on that connection (`default`, `emails`). Workers can be told which queues to process and in which order.

<a name="driver-prerequisites"></a>

### Driver Notes and Prerequisites

<a name="sync-driver"></a>

#### Sync

The `sync` driver runs the job immediately, in the same request. The job still goes through JSON serialization, so payload mistakes show up during development. If the job throws, its `Failed` method is called and the exception is rethrown to the code that dispatched it. `Tries`, `Backoff`, and `Timeout` do not apply.

<a name="database-driver"></a>

#### Database

The `database` driver stores jobs in a `jobs` table and failed jobs in `failed_jobs`. New applications already include this migration in `database/migrations`:

```csharp
[Migration("0001_01_01_000001_create_jobs_table")]
public class CreateJobsTable : Migration
{
    public override void Up()
    {
        Schema.Create("jobs", t =>
        {
            t.Id();
            t.String("queue").Index();
            t.Text("payload");
            t.Integer("attempts");
            t.BigInteger("reserved_at").Nullable();
            t.BigInteger("available_at");
            t.BigInteger("created_at");
        });

        Schema.Create("failed_jobs", t =>
        {
            t.Id();
            t.String("uuid").Unique();
            t.Text("connection");
            t.Text("queue");
            t.Text("payload");
            t.Text("exception");
            t.DateTime("failed_at");
        });
    }

    public override void Down()
    {
        Schema.DropIfExists("failed_jobs");
        Schema.DropIfExists("jobs");
    }
}
```

Workers claim a job with a conditional `UPDATE` rather than `SELECT ... FOR UPDATE`, so any number of workers can process the same queue without running a job twice, on every supported database including SQLite.

<a name="creating-jobs"></a>

## Creating Jobs

<a name="class-structure"></a>

### Class Structure

A job extends `DotBlaze.Job` and implements `Handle`. Add the `IShouldQueue` marker to send it through the queue. Jobs usually live in `app/Jobs`:

```csharp
namespace App.Jobs;

public class SendWelcomeEmail : Job, IShouldQueue
{
    public required User User { get; init; }
    public required string Subject { get; init; }

    public override int Tries => 3;

    public override async Task Handle()
    {
        Log.Info("Welcoming {Email}", User.Email);
        // ...
    }
}
```

The job's data, its payload, is every public property with a setter or `init`. These are serialized to JSON when the job is dispatched and set again when it runs.

> [!WARNING]
> Primary constructors are not supported: their parameters become private fields, which are not serialized. Use `required` properties instead. `Handle` takes no parameters either, because the job is recreated from JSON rather than by dependency injection.

<a name="models-in-job-payloads"></a>

### Models in Job Payloads

A model in the payload is stored as its id only and is fetched again when the job runs, like Laravel's `SerializesModels`. The job therefore always sees the current data, not a stale copy:

```csharp
var user = await User.Create(new { Name = "Ali", Email = "ali@example.com", Password = "secret" });
await new SendWelcomeEmail { User = user, Subject = "Welcome!" }.Dispatch();

user.Name = "Renamed before the job runs";
await user.Save();

// When the job runs, User.Name is "Renamed before the job runs".
```

Soft deleted models are still found. If the model was deleted, the job throws a `ModelNotFoundException` and fails. Relationships loaded on the model are not kept; load them again in `Handle`.

<a name="using-services"></a>

### Using Services

Facades work inside `Handle`, because each job runs in its own service scope. For other services, call `Service<T>()`:

```csharp
public override async Task Handle()
{
    var http = Service<IHttpClientFactory>().CreateClient();
    // ...
}
```

<a name="dispatching-jobs"></a>

## Dispatching Jobs

Create the job and await `Dispatch()`:

```csharp
await new SendWelcomeEmail { User = user, Subject = "Welcome!" }.Dispatch();
```

> [!WARNING]
> The job is sent when the dispatch is **awaited**. `new SendWelcomeEmail { ... }.Dispatch();` without `await` does nothing.

`Queue.Push(job)` queues a job too, and accepts the queue, delay, and connection as optional arguments.

<a name="delayed-dispatching"></a>

### Delayed Dispatching

```csharp
await new SendReminder { User = user }.Dispatch().Delay(TimeSpan.FromMinutes(10));

await Queue.Later(TimeSpan.FromMinutes(10), new SendReminder { User = user });
```

<a name="customizing-the-queue-and-connection"></a>

### Customizing the Queue and Connection

```csharp
await new SendWelcomeEmail { User = user, Subject = "Hi" }
    .Dispatch()
    .OnQueue("emails")
    .OnConnection("database");
```

<a name="jobs-that-run-immediately"></a>

### Jobs That Run Immediately

A job without `IShouldQueue` is not queued at all: `Dispatch()` calls `Handle` right away, like Laravel's `dispatch()` of a non-queued job. `Queue.Push` always queues, with or without the marker.

<a name="max-attempts-and-backoff"></a>

### Max Attempts and Backoff

By default a job is tried once. Override `Tries` to retry it, and `Backoff` for the delay in seconds before each retry; the last value is used for any further retries:

```csharp
public override int Tries => 3;
public override int[] Backoff => [10, 60];   // 10s before the 2nd attempt, 60s before the 3rd
```

`Attempts` tells the job which attempt is running (1 for the first):

```csharp
public override Task Handle()
{
    if (Attempts == 1) throw new InvalidOperationException("first attempt fails");
    return Task.CompletedTask;
}
```

<a name="timeouts"></a>

### Timeouts

Override `Timeout` to limit how long one attempt may run:

```csharp
public class ImportFeed : Job, IShouldQueue
{
    public required string Url { get; init; }
    public override TimeSpan? Timeout => TimeSpan.FromSeconds(60);

    public override async Task Handle()
    {
        var response = await Http.Get(Url);              // stops automatically on timeout
        await Storage.Put("feeds/latest.xml", response.Body);
        await Task.Delay(1000, Cancellation);             // pass the token to anything async
    }
}
```

.NET cannot kill running code, so DotBlaze combines .NET's cooperative cancellation with Laravel's approach:

1. When `Timeout` passes, the job's `Cancellation` token is cancelled. The [`Http` client](http-client.md) uses it automatically; pass it to EF Core, file, and delay calls yourself. If the job stops by throwing `OperationCanceledException`, the attempt fails with a `JobTimeoutException` and is retried or moved to `failed_jobs` as usual, and the worker carries on.
2. A job that ignores the token gets a 10 second grace period. If it is still running after that, `queue:work` records the failed attempt (it is retried later if it has tries left) and then **exits with code 1**, so a process supervisor can start a fresh worker. A worker [inside the web app](#running-the-worker-inside-the-web-app) cannot exit; it moves the job straight to `failed_jobs` without retrying (it may still be running) and logs a critical message.
3. A worker refuses to start when any job's `Timeout` plus the grace period is not shorter than the connection's `retry_after`, because the still-running job would be handed to another worker. Raise `retry_after` or lower the timeout.

<a name="running-the-queue-worker"></a>

## Running the Queue Worker

<a name="the-queue-work-command"></a>

### The `queue:work` Command

The worker processes jobs from the `database` driver until you stop it. Running it on a connection with another driver, such as `sync`, throws an `InvalidOperationException`:

```shell
dotnet run -- queue:work
```

| Option | Description |
|---|---|
| `--queue=emails,default` | Queues to process, in priority order. Defaults to `default`. |
| `--connection=name` | Queue connection from `config/queue.json`. Defaults to the configured `default`. |
| `--sleep=3` | Seconds to wait when every queue is empty. |
| `--stop-when-empty` | Exit once the queues are empty, instead of waiting. |

Press `Ctrl+C` (or send `SIGTERM`) to stop: the worker finishes the current job first.

The worker is a long-running process that loads your code once. Restart it after deploying new code.

<a name="queue-priorities"></a>

### Queue Priorities

After each job, the worker starts again from the first queue in `--queue`, so a job from the second queue only runs when the first is empty:

```shell
dotnet run -- queue:work --queue=high,default
```

<a name="running-the-worker-inside-the-web-app"></a>

### Running the Worker Inside the Web App

For small apps, set `"worker": true` in `config/queue.json` to run a worker as a background service of the web app. It processes the queues in `worker_queues` on the default connection, checking every 3 seconds when they are empty:

```json
{
  "default": "database",
  "worker": true,
  "worker_queues": "high,default",
  "connections": { "database": { "driver": "database", "retry_after": 90 } }
}
```

It stops with the app, and cannot recover from a job that ignores its timeout (see [Timeouts](#timeouts)). For anything heavier, run `queue:work` as a separate process.

<a name="job-expiration"></a>

### Job Expiration

`retry_after` (seconds, default `90`) is how long a claimed job may stay reserved. After that, DotBlaze assumes the worker died and hands the job to another worker. Keep it longer than your slowest job.

<a name="supervisor-configuration"></a>

### Supervisor Configuration

In production, keep `queue:work` running with a process supervisor (systemd, Docker's `restart` policy, Kubernetes, Supervisor) so it is restarted after a crash, a deploy, or the exit described in [Timeouts](#timeouts). Run several worker processes to process jobs in parallel. For example, with systemd:

```ini
[Service]
WorkingDirectory=/var/www/app
ExecStart=/usr/bin/dotnet App.dll queue:work --queue=high,default
Restart=always
```

<a name="dealing-with-failed-jobs"></a>

## Dealing With Failed Jobs

When a job has used up its tries, it is removed from `jobs` and stored in `failed_jobs` together with the exception and the name of the queue connection it failed on. Failed jobs are always stored in the default database connection's `failed_jobs` table, whichever connection the job ran on.

<a name="cleaning-up-after-failed-jobs"></a>

### Cleaning Up After Failed Jobs

Override `Failed` to react when a job fails for good, for example to notify someone:

```csharp
public override Task Failed(Exception exception)
{
    Log.Error(exception, "Import of {Url} failed", Url);
    return Task.CompletedTask;
}
```

With the `database` driver, `Failed` runs once, after the last attempt; an exception thrown by `Failed` is logged and ignored. With `sync`, it runs whenever the job throws.

<a name="retrying-failed-jobs"></a>

### Retrying Failed Jobs

```shell
dotnet run -- queue:failed          # list failed jobs
dotnet run -- queue:retry 5         # push failed job #5 back onto its queue connection
dotnet run -- queue:retry all       # push all failed jobs back
dotnet run -- queue:flush           # delete all failed jobs
```

A retried job starts again with a fresh attempt count.

> [!NOTE]
> These commands read the `failed_jobs` table on the default database connection. `queue:retry` pushes each job back onto the queue connection it failed on (the `connection` column of `failed_jobs`). `queue:retry` with a missing or invalid id prints the usage line and exits with `1`.

<a name="testing"></a>

## Testing

`Queue.Fake()` records dispatched jobs instead of queueing them:

```csharp
var queue = Queue.Fake();

await new SendWelcomeEmail { User = user, Subject = "Hi" }.Dispatch().OnQueue("emails");

queue.AssertPushed<SendWelcomeEmail>(j => j.User.Id == user.Id);
queue.AssertPushedOn<SendWelcomeEmail>("emails");
queue.AssertNotPushed<ImportFeed>();
```

To run queued jobs for real in a test, resolve the `Worker` service and call `RunNext("default")`, which processes one job and returns `false` when the queue is empty. See [Fakes](mocking.md#queue-fake) and [Database Testing](database-testing.md#running-queued-jobs).

<a name="not-yet-available"></a>

## Not Yet Available

- **Job chaining and batching** (`Bus::chain`, `Bus::batch`), unique jobs, rate limiting, and job middleware are not built.
- **`afterCommit`** is not available. With the `database` driver on the same database connection, a job dispatched inside a [transaction](database.md#database-transactions) is part of that transaction.
