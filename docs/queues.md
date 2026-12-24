# Queues

- [Introduction](#introduction)
- [Complete Example: Dispatch and Process a Job](#complete-example)
    - [Connections vs. Queues](#connections-vs-queues)
    - [Driver Notes and Prerequisites](#driver-prerequisites)
- [Creating Jobs](#creating-jobs)
    - [Class Structure](#class-structure)
    - [Models in Job Payloads](#models-in-job-payloads)
    - [Using Services](#using-services)
- [Dispatching Jobs](#dispatching-jobs)
    - [Delayed Dispatching](#delayed-dispatching)
    - [Customizing the Queue and Connection](#customizing-the-queue-and-connection)
    - [Queue Routing](#queue-routing)
    - [Jobs That Run Immediately](#jobs-that-run-immediately)
    - [Max Attempts and Backoff](#max-attempts-and-backoff)
    - [Timeouts](#timeouts)
    - [Releasing a Job](#releasing-a-job)
    - [Jobs and Database Transactions](#jobs-and-database-transactions)
- [Unique Jobs](#unique-jobs)
- [Encrypted Jobs](#encrypted-jobs)
- [Job Middleware](#job-middleware)
    - [Throttling Exceptions](#throttling-exceptions)
- [Job Chaining](#job-chaining)
- [Job Batching](#job-batching)
    - [Defining and Dispatching Batches](#dispatching-batches)
    - [Inspecting and Cancelling Batches](#inspecting-batches)
    - [Batch Failures](#batch-failures)
- [Running the Queue Worker](#running-the-queue-worker)
    - [The `queue:work` Command](#the-queue-work-command)
    - [Queue Priorities](#queue-priorities)
    - [Running the Worker Inside the Web App](#running-the-worker-inside-the-web-app)
    - [Restarting Workers After a Deploy](#restarting-workers)
    - [Pausing Queues](#pausing-queues)
    - [Job Expiration](#job-expiration)
    - [Supervisor Configuration](#supervisor-configuration)
- [The Queue Manager](#the-queue-manager)
    - [Configuring Supervisors](#configuring-supervisors)
    - [Balancing Strategies](#balancing-strategies)
    - [Environments](#queue-manager-environments)
    - [Running the Queue Manager](#running-the-queue-manager)
    - [Deploying](#deploying-the-queue-manager)
- [Dealing With Failed Jobs](#dealing-with-failed-jobs)
    - [Cleaning Up After Failed Jobs](#cleaning-up-after-failed-jobs)
    - [Retrying Failed Jobs](#retrying-failed-jobs)
- [Clearing Queues](#clearing-queues)
- [Monitoring Queues](#monitoring-queues)
- [Testing](#testing)

<a name="complete-example"></a>

## Complete Example: Dispatch and Process a Job

Use the [Blog template](examples.md#sample-conventions), whose migrations and queue configuration include the database driver. Add this file:

```csharp
// app/Jobs/DocumentationReceipt.cs
using DotBlaze;

namespace Blog.Jobs;

public class DocumentationReceipt : Job, IShouldQueue
{
    public Guid ReceiptId { get; init; }
    public override int Tries => 3;
    public override int[] Backoff => [5, 15];
    public override TimeSpan? Timeout => TimeSpan.FromSeconds(30);

    public override async Task Handle()
    {
        Cancellation.ThrowIfCancellationRequested();
        await Storage.Disk("local").Put(
            $"documentation/{ReceiptId:N}.txt", "The documentation job completed.");
        Log.Info("Documentation receipt {Id} written", ReceiptId);
    }
}

public class DispatchDocumentationReceipt : Command
{
    public override string Signature => "demo:queue";
    public override async Task<int> Handle()
    {
        var id = Guid.NewGuid();
        await new DocumentationReceipt { ReceiptId = id }.Dispatch()
            .OnConnection("database").OnQueue("documentation");
        Line($"Queued documentation/{id:N}.txt");
        return 0;
    }
}
```

Run these sequentially from `Blog`:

```shell
dotblaze migrate
dotblaze demo:queue
dotblaze queue:work --connection=database --queue=documentation --stop-when-empty
dotblaze queue:failed
```

Expected: dispatch prints a relative receipt path; the worker creates it under the configured private `local` disk (`storage/app/private` in the template); `queue:failed` has no new entry. Dispatch chooses the database connection explicitly even if the default is `sync`. The serialized GUID makes retries write the same receipt with the same content.

Keep the job timeout below the connection's `retry_after`, and configure the same storage path/driver in separate web/worker processes. `Queue.Fake()` proves dispatch only; it cannot prove that `Handle` executed. See [`QueueTest.cs`](../tests/DotBlaze.Tests/QueueTest.cs) for real worker tests.

<a name="introduction"></a>

## Introduction

Queues move slow work, such as sending email or calling an external API, out of the HTTP request. DotBlaze has its own queue engine, modelled on Laravel's: jobs are serialized to JSON, stored by a queue driver, and run by a worker process.

The configuration lives in `config/Queue.cs`:

```csharp
public class QueueConfig : ConfigFile
{
    public override object Values() => new
    {
        @default = "database",
        worker = false,
        connections = new
        {
            sync = new { driver = "sync" },
            database = new { driver = "database", queue = "default", retry_after = 90 },
            redis = new { driver = "redis", connection = "default", queue = "default", retry_after = 90 },
        },
    };
}
```

| Key | Description |
|---|---|
| `default` | The queue connection used when none is given. Defaults to `sync`. |
| `worker` | `true` runs a worker inside the web app, see [below](#running-the-worker-inside-the-web-app). |
| `worker_queues` | Comma-separated queues for that in-app worker. Defaults to `default`. |
| `connections.*.driver` | `sync`, `database`, `redis` (package `DotBlaze.Redis`, see [Redis](redis.md#queues)), or [`failover`](#queue-failover). Defaults to the connection name. |
| `connections.*.connections` | For `failover`: the connections to try, in order. |
| `connections.*.queue` | The queue jobs go to when none is given. Defaults to `default`. |
| `connections.*.retry_after` | Seconds after which a reserved job counts as abandoned and is handed out again. Defaults to `90`. |
| `connections.*.connection` | `database`: the [database connection](database.md#configuration) holding the `jobs` table (default: the default connection). `redis`: the [Redis connection](redis.md#configuration) (default: `default`). |

<a name="connections-vs-queues"></a>

### Connections vs. Queues

As in Laravel, a *connection* is a backend (`sync`, `database`, `redis`, `sqs`), and a *queue* is a named list of jobs on that connection (`default`, `emails`). Workers can be told which queues to process and in which order.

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

Workers claim a job with a conditional `UPDATE` rather than `SELECT ... FOR UPDATE`, preventing competing workers from claiming the same available reservation on every supported database including SQLite. Delivery is still at least once: a crash or expired reservation can cause a retry after side effects have already occurred. Make jobs idempotent.

<a name="sqs-driver"></a>

#### Amazon SQS

The `sqs` driver lives in a separate package, which DotBlaze loads when a connection uses it:

```shell
dotnet add package DotBlaze.Aws
```

```csharp
sqs = new
{
    driver = "sqs",
    key = Env("AWS_ACCESS_KEY_ID"),
    secret = Env("AWS_SECRET_ACCESS_KEY"),
    region = "us-east-1",
    prefix = "https://sqs.us-east-1.amazonaws.com/your-account-id",
    queue = "default",
    suffix = "",          // e.g. "-staging", added to every queue name
    retry_after = 90,
},
```

Create the queues in AWS first. Without `prefix`, the URL of a queue is looked up by its name. Without `key` and `secret`, the AWS SDK looks for credentials itself, such as the server's role. `endpoint` points to a local stand-in.

- A received job is hidden from other workers for `retry_after` seconds, whatever the visibility timeout of the queue is. SQS counts the attempts.
- SQS delays a job by at most **15 minutes**; a longer delay throws. A released job (`Release`, `Backoff`) can wait up to 12 hours.
- The queue's own dead-letter settings also apply. Allow more receives there than the `Tries` of your jobs, or SQS moves jobs away before they are recorded in `failed_jobs`.
- `queue:monitor` and `queue:clear` work with SQS's approximate counts. SQS allows clearing a queue once a minute.
- A queue whose name ends in `.fifo` keeps its order: all its jobs are in one message group, so one runs at a time. FIFO queues cannot delay single jobs.

<a name="queue-failover"></a>

#### Failover

The `failover` driver pushes a job to the first of its connections that accepts it:

```csharp
@default = "failover",
connections = new
{
    failover = new { driver = "failover", connections = new[] { "redis", "database" } },
    redis = new { driver = "redis", connection = "default" },
    database = new { driver = "database" },
},
```

When a push fails, the error is logged, a `QueueFailedOver` event is dispatched, and the next connection gets the job. If the last one fails too, its exception is thrown.

`failover` only dispatches. Run a worker for **each** of its connections, by name: `dotblaze queue:work redis` and `dotblaze queue:work database`. A connection to `sync` runs the job at once; a job that throws there is a failed job and is not pushed again.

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

<a name="queue-routing"></a>

### Queue Routing

`Queue.Route` sets the queue, the connection, or both for a job class in one place. Call it in the `Boot` method of a [service provider](providers.md):

```csharp
Queue.Route<ProcessPodcast>(queue: "podcasts", connection: "redis");
Queue.Route<IReportJob>(queue: "reports");
```

A base class or an interface routes every job that extends or implements it. The job's own class comes first, then the nearest base class, then interfaces in the order they were registered. Queued listeners, mailables, and notifications can be routed the same way. A queue or connection given at dispatch wins, also for a chain or a batch.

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

A job that does not override `Tries`, `Backoff`, or `Timeout` uses the worker's `--tries`, `--backoff`, and `--timeout` (or those of its [queue manager supervisor](#configuring-supervisors)), and otherwise one try, no delay, and no time limit. Queued listeners work the same way.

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

<a name="releasing-a-job"></a>

### Releasing a Job

`Release(seconds)` stops the current attempt and puts the job back on the queue, like Laravel's `release()`. It is not a failure, but it counts as an attempt; a job attempted more often than its `Tries` is moved to `failed_jobs` with a `MaxAttemptsExceededException`:

```csharp
public override int Tries => 10;

public override async Task Handle()
{
    if (!await Api.IsUp()) Release(30);   // try again in 30 seconds
    ...
}
```

<a name="jobs-and-database-transactions"></a>

### Jobs and Database Transactions

A job dispatched inside a [transaction](database.md#database-transactions) may run before the transaction commits (on another worker, which cannot see the new rows yet), or after it rolled back. `AfterCommit()` pushes it only once the transaction commits, and drops it on rollback:

```csharp
await DB.Transaction(async () =>
{
    var order = await Order.Create(...);
    await new SendOrderConfirmation { Order = order }.Dispatch().AfterCommit();
});
```

Make it the default for a job with `public override bool AfterCommit => true;`, or for a whole connection with `after_commit = true` in `config/Queue.cs`; `BeforeCommit()` then opts one dispatch out. Without a transaction, the job is pushed right away.

<a name="unique-jobs"></a>

## Unique Jobs

`IShouldBeUnique` makes sure only one copy of a job is on the queue: while one is waiting or running, dispatching another does nothing. `UniqueId` says what makes two dispatches the same (default: the job type alone):

```csharp
public class UpdateSearchIndex : Job, IShouldQueue, IShouldBeUnique
{
    public required long ProductId { get; init; }

    public override string UniqueId => ProductId.ToString();
    public override int UniqueFor => 3600;   // the lock lasts at most an hour (default: one day)

    public override Task Handle() { ... }
}
```

The lock is a [cache lock](cache.md#atomic-locks), released when the job succeeds or fails for good; use the `redis` cache store so it holds across servers. With `IShouldBeUniqueUntilProcessing`, the lock is released as soon as the job starts, so a new one can be queued while it runs.

<a name="encrypted-jobs"></a>

## Encrypted Jobs

Implement `IShouldBeEncrypted` to encrypt the job's data with [`APP_KEY`](encryption.md) while it is on the queue and in `failed_jobs`:

```csharp
public class SendTaxForm : Job, IShouldQueue, IShouldBeEncrypted
{
    public required string TaxNumber { get; init; }
    // ...
}
```

It also works on queued listeners, mailables, and notifications. The class name and [context](context.md) data stay readable.

<a name="job-middleware"></a>

## Job Middleware

Middleware wraps a job's `Handle`. Return it from `Middleware()`:

```csharp
public override IEnumerable<IJobMiddleware> Middleware() =>
[
    new RateLimited($"backups:{UserId}", maxAttempts: 1, decaySeconds: 3600),
    new WithoutOverlapping($"user:{UserId}").DontRelease(),
    Skip.When(() => User.Unsubscribed),
];
```

| Middleware | |
|---|---|
| `RateLimited(key, maxAttempts, decaySeconds)` | Runs at most that many jobs with the key per window; others are released until it resets. |
| `WithoutOverlapping(key, releaseAfter, expireAfter)` | Never two jobs with the key at once (a cache lock). An overlapping job is released after `releaseAfter` seconds, or dropped with `.DontRelease()`. |
| `ThrottlesExceptions(maxAttempts, decaySeconds)` | See [Throttling Exceptions](#throttling-exceptions). |
| `Skip.When(condition)` / `Skip.Unless(condition)` | Skip the job (it counts as done). |

Write your own by implementing `IJobMiddleware`:

```csharp
public class LogDuration(ILogger log) : IJobMiddleware
{
    public async Task Handle(Job job, Func<Task> next)
    {
        var started = Stopwatch.StartNew();
        await next();
        log.LogInformation("{Job} took {Ms}ms", job.GetType().Name, started.ElapsedMilliseconds);
    }
}
```

Throwing from middleware fails the attempt like an exception in `Handle`; `throw new JobReleasedException(seconds)` releases the job.

<a name="throttling-exceptions"></a>

### Throttling Exceptions

`ThrottlesExceptions` stops jobs from calling a service that is down. After 10 exceptions within 5 minutes, jobs with the same key wait until those 5 minutes are over:

```csharp
public override int Tries => 20;

public override IEnumerable<IJobMiddleware> Middleware() =>
[
    new ThrottlesExceptions(maxAttempts: 10, decaySeconds: 300).By("payment-api").Backoff(30),
];
```

- Until the limit is reached, an exception releases the job to run again after `Backoff` seconds (default `0`).
- Every release counts as an attempt, so set `Tries` high enough. A job that uses them up fails with `MaxAttemptsExceededException`.
- `By(key)` lets several job classes share the count; the default is the job's own class.
- `When(e => e is HttpRequestException)` counts only some exceptions; others fail the attempt as usual.
- `Report()` also reports the exceptions, which are otherwise only counted.
- A job that succeeds resets the count.

<a name="job-chaining"></a>

## Job Chaining

A chain runs jobs one after another; each is queued when the previous one succeeds. When a job fails for good, the rest are not run and the `Catch` job, if any, is dispatched:

```csharp
await Bus.Chain(
        new ProcessPodcast { Podcast = podcast },
        new OptimizePodcast { Podcast = podcast },
        new ReleasePodcast { Podcast = podcast })
    .OnQueue("podcasts")
    .Catch(new NotifyPodcastFailed { Podcast = podcast })
    .Dispatch();
```

<a name="job-batching"></a>

## Job Batching

A batch runs jobs in parallel, tracks their progress, and dispatches callback jobs when they are done. Batches are stored in the `job_batches` table, which the application template's jobs migration creates. For an older app, add it in a migration:

```csharp
Schema.Create("job_batches", t =>
{
    t.String("id", 36);
    t.String("name");
    t.Integer("total_jobs");
    t.Integer("pending_jobs");
    t.Integer("failed_jobs");
    t.Text("failed_job_ids");
    t.Text("options");
    t.BigInteger("cancelled_at").Nullable();
    t.BigInteger("created_at");
    t.BigInteger("finished_at").Nullable();
    t.Primary("id");
});
```

<a name="dispatching-batches"></a>

### Defining and Dispatching Batches

```csharp
var batch = await Bus.Batch(
        new ImportCsv { Start = 1, End = 100 },
        new ImportCsv { Start = 101, End = 200 })
    .Named("Import CSV")
    .Then(new NotifyImportDone { UserId = user.Id })       // every job succeeded
    .Catch(new NotifyImportFailed { UserId = user.Id })    // the first job failure
    .Finally(new CleanUpImport())                          // every job has run
    .OnQueue("imports")
    .Dispatch();

return Redirect($"/imports/{batch.Id}");
```

The callbacks are jobs too, queued on the batch's queue. Inside any job of the batch (or a callback), `await Batch()` returns the batch.

<a name="inspecting-batches"></a>

### Inspecting and Cancelling Batches

```csharp
var batch = await Bus.FindBatch(id);

batch.TotalJobs; batch.PendingJobs; batch.FailedJobs; batch.ProcessedJobs;
batch.Progress;      // 0-100
batch.Finished; batch.Cancelled; batch.HasFailures;

await batch.Add(new ImportCsv { Start = 201, End = 300 });   // more jobs, while it has not finished
await batch.Cancel();
```

Cancelling does not stop jobs that are already queued. Like in Laravel, jobs check it themselves:

```csharp
public override async Task Handle()
{
    if (await BatchCancelled()) return;
    ...
}
```

<a name="batch-failures"></a>

### Batch Failures

By default the first job that fails for good cancels the batch: `Catch` is dispatched, `Then` is not, and `Finally` still runs once every job has run. `AllowFailures()` keeps the batch going; `Catch` is still dispatched for the first failure. `FailedJobIds` contains job UUIDs, not numeric `failed_jobs.id` values. Use `queue:failed` to find the numeric ID required by `queue:retry`.

<a name="running-the-queue-worker"></a>

## Running the Queue Worker

<a name="the-queue-work-command"></a>

### The `queue:work` Command

The worker processes jobs from a worker-capable driver such as `database` or the optional `redis` driver until stopped. A `sync` connection runs inline and cannot be consumed by `queue:work`:

```shell
dotblaze queue:work
```

| Option | Description |
|---|---|
| `--queue=emails,default` | Queues to process, in priority order. Defaults to `default`. |
| `--connection=name` | Queue connection from `config/Queue.cs`. Defaults to the configured `default`. |
| `--sleep=3` | Seconds to wait when every queue is empty. |
| `--stop-when-empty` | Exit once the queues are empty, instead of waiting. |
| `--memory=0` | Exit after a job once the process uses this many megabytes (0 = no limit). The exit code is `12`. |
| `--max-jobs=0` | Exit after this many jobs (0 = no limit). |
| `--max-time=0` | Exit after this many seconds, once the current job is done (0 = no limit). |
| `--tries=` | Tries for jobs that do not override `Tries`. |
| `--backoff=` | Retry delays in seconds (`10,60`) for jobs that do not override `Backoff`. |
| `--timeout=` | Time limit in seconds for jobs that do not override `Timeout`. Like a job's own timeout, it must be shorter than `retry_after`. |
| `--supervised` | Used by the [queue manager](#the-queue-manager): stop when "stop" or the end of input arrives, and report each job's run time. |

Press `Ctrl+C` (or send `SIGTERM`) to stop: the worker finishes the current job first.

The worker is a long-running process that loads your code once. Restart it after deploying new code.

<a name="queue-priorities"></a>

### Queue Priorities

After each job, the worker starts again from the first queue in `--queue`, so a job from the second queue only runs when the first is empty:

```shell
dotblaze queue:work --queue=high,default
```

<a name="running-the-worker-inside-the-web-app"></a>

### Running the Worker Inside the Web App

For small apps, set `worker = true` in `config/Queue.cs` to run a worker as a background service of the web app. It processes the queues in `worker_queues` on the default connection, checking every 3 seconds when they are empty:

```csharp
public override object Values() => new
{
    @default = "database",
    worker = true,
    worker_queues = "high,default",
    connections = new { database = new { driver = "database", retry_after = 90 } },
};
```

It stops with the app, and cannot recover from a job that ignores its timeout (see [Timeouts](#timeouts)). For anything heavier, run `queue:work` as a separate process.

<a name="restarting-workers"></a>

### Restarting Workers After a Deploy

A worker keeps running the code it was started with. After a deploy, run:

```shell
dotblaze queue:restart
```

Every `queue:work` process stops after its current job, and its [process supervisor](#supervisor-configuration) starts it again with the new code. The signal goes through the default [cache](cache.md) store, which must be `database` or `redis`; clearing the cache is not a restart. The worker inside the web app ignores it, because it restarts with the app. For `queue:manager`, use [`queue:manager:terminate`](#deploying-the-queue-manager).

<a name="pausing-queues"></a>

### Pausing Queues

Workers finish their current job but take no new ones from a paused queue. Jobs can still be dispatched to it:

```shell
dotblaze queue:pause emails              # on the default connection
dotblaze queue:pause redis:emails        # on another connection
dotblaze queue:pause emails --for=600    # resumes by itself after 10 minutes
dotblaze queue:continue emails

dotblaze queue:pause --all               # every queue of every connection
dotblaze queue:continue --all            # queues paused by name stay paused
```

In code, use `Queue.Pause("emails")`, `Queue.Resume("emails")`, and `Queue.IsPaused("emails")`. Like `queue:restart`, this needs a shared cache store; clearing the cache resumes every queue. Workers check once per second at most.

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

To run several workers and balance them between queues automatically, use the [queue manager](#the-queue-manager) instead.

<a name="the-queue-manager"></a>

## The Queue Manager

`queue:manager` runs and watches many `queue:work` processes for you, like Laravel Horizon. For Horizon's dashboard, add the [`DotBlaze.Horizon`](horizon.md) package. You describe groups of workers, called supervisors, in `config/Queue.cs`; the manager starts them as child processes, moves workers between queues by workload, restarts workers that stop, and passes on Ctrl+C or `SIGTERM` so every worker finishes its current job.

Each worker is a separate process, so a job that ignores its timeout or leaks memory only takes its own worker down; the manager starts a fresh one.

<a name="configuring-supervisors"></a>

### Configuring Supervisors

```csharp
public override object Values() => new
{
    @default = "redis",
    connections = new { redis = new { driver = "redis", connection = "default", retry_after = 90 } },
    manager = new
    {
        supervisors = new Dictionary<string, object>
        {
            ["supervisor-1"] = new
            {
                connection = "redis",
                queue = new[] { "default" },
                balance = "auto",
                auto_scaling_strategy = "time",
                min_processes = 1,
                max_processes = 10,
                balance_max_shift = 1,
                balance_cooldown = 3,
                memory = 512,
                tries = 3,
                timeout = 60,
                backoff = new[] { 10, 60 },
                nice = 0,
            },
            ["supervisor-2"] = new
            {
                queue = new[] { "agent", "terminal" },
                max_processes = 4,
            },
        },
    },
};
```

Supervisor names such as `supervisor-1` are not valid C# names, so `supervisors` is a dictionary.

| Key | Default | Description |
|---|---|---|
| `connection` | `queue.default` | The queue connection. It needs a worker driver (`database` or `redis`). |
| `queue` | `["default"]` | The queues, highest priority first. A comma-separated string works too. |
| `balance` | `auto` | `auto`, `simple`, or `off`; see [Balancing Strategies](#balancing-strategies). |
| `auto_scaling_strategy` | `time` | For `auto`: `time` or `size`. |
| `min_processes` | `1` | For `auto`: workers each queue keeps, even when it is empty. `0` is allowed. |
| `max_processes` | `1` | Workers of this supervisor in total. |
| `balance_max_shift` | `1` | For `auto`: workers a queue gains or loses per balancing step. |
| `balance_cooldown` | `3` | For `auto`: seconds between balancing steps. |
| `memory` | `512` | A worker that uses this many megabytes is replaced after its current job (`0` = no limit). An idle .NET worker uses about 130 MB. |
| `max_jobs` | `0` | A worker is replaced after this many jobs (`0` = no limit). |
| `max_time` | `0` | A worker is replaced after this many seconds (`0` = no limit). |
| `tries` | | Tries for jobs that do not override `Tries`. |
| `timeout` | | Seconds a job that does not override `Timeout` may run. It must be shorter than the connection's `retry_after`. |
| `backoff` | | Retry delays in seconds for jobs that do not override `Backoff`: a number or a list. |
| `nice` | `0` | Process priority of the workers, from `-20` (highest) to `19` (lowest). A negative value needs root. On Windows, it maps to a priority class. |
| `sleep` | `3` | Seconds a worker waits when its queues are empty. |

The keys match Horizon's options in snake_case: `maxProcesses` is `max_processes`, `autoScalingStrategy` is `auto_scaling_strategy`, and so on. `balance = false` is the same as `"off"`.

The manager checks every supervisor when it starts and refuses to run with a message naming the problem, for example an unknown `balance` or a `max_processes` smaller than `min_processes` × queues.

<a name="balancing-strategies"></a>

### Balancing Strategies

- **`auto`**: each queue has its own workers. Every `balance_cooldown` seconds the manager reads how many jobs wait in each queue and moves workers toward the queues with the most work, at most `balance_max_shift` per queue per step. Each queue keeps `min_processes`, the total stays within `max_processes`, and a queue never gets more workers than it has jobs. With `auto_scaling_strategy` `time`, a queue's workload is its waiting jobs times their average run time (measured by the workers), so a queue of slow jobs gets more workers than a queue of quick ones with the same length. With `size`, only the number of jobs counts.
- **`simple`**: `max_processes` workers split evenly between the queues, and they stay there.
- **`off`**: `max_processes` workers that all process every queue in priority order, like `queue:work --queue=a,b`.

Scaling down asks the newest workers to stop: each one finishes its current job first.

<a name="queue-manager-environments"></a>

### Environments

`environments` overrides supervisor keys per environment (the `ASPNETCORE_ENVIRONMENT` / `DOTNET_ENVIRONMENT` name; `local` also matches `Development`). When the current environment has a section, only the supervisors named in it run; otherwise every supervisor runs with its defaults:

```csharp
manager = new
{
    supervisors = new Dictionary<string, object>
    {
        ["supervisor-1"] = new { queue = new[] { "default" }, max_processes = 3 },
    },
    environments = new
    {
        production = new Dictionary<string, object>
        {
            ["supervisor-1"] = new { max_processes = 10, balance_max_shift = 2 },
        },
        local = new Dictionary<string, object>
        {
            ["supervisor-1"] = new { max_processes = 2 },
        },
    },
},
```

<a name="running-the-queue-manager"></a>

### Running the Queue Manager

```shell
dotblaze queue:manager
```

The manager prints each worker's output prefixed with its supervisor, queues, and process id, and logs every scaling step and restart. In another terminal, `queue:manager:status` shows the running managers, with the workers, waiting jobs, and average run time of every queue:

```shell
dotblaze queue:manager:status
```

```text
Queue manager 11732 (Production): running since 2026-11-27 08:47:30
  supervisor-1  redis  balance auto, max 5
    default                  workers 4/4  pending 36  avg 1023 ms
    emails                   workers 1/1  pending 0  avg 250 ms
```

`workers 4/3` means 4 workers are running while the target is 3: one is finishing its last job.

A worker that stops by itself, because of `memory`, `max_jobs`, `max_time`, or a job that [ignored its timeout](#timeouts), is replaced at once. A worker that fails within 10 seconds of starting, for example because the database is down, is restarted after 1, 2, 4, and up to 60 seconds. If the manager itself is killed, its workers see their input close and stop after the current job, so none are left behind.

<a name="deploying-the-queue-manager"></a>

### Deploying

Run `queue:manager` under a process supervisor, like `queue:work`:

```ini
[Service]
WorkingDirectory=/var/www/app
ExecStart=/usr/bin/dotnet App.dll queue:manager
Restart=always
# Give the longest job time to finish when stopping.
TimeoutStopSec=300
```

After deploying new code, run `queue:manager:terminate`. Every manager of the application on that machine stops its workers after their current job and exits, and the process supervisor starts it again with the new code:

```shell
dotnet App.dll queue:manager:terminate
```

The manager keeps its status in `storage/framework/queue-manager`, so `status` and `terminate` see managers on the same machine; run them on each server.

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
dotblaze queue:failed          # list failed jobs
dotblaze queue:retry 5         # push failed job #5 back onto its queue connection
dotblaze queue:retry all       # push all failed jobs back
dotblaze queue:forget 5        # delete failed job #5
dotblaze queue:flush           # delete all failed jobs
```

A retried job starts again with a fresh attempt count.

> [!NOTE]
> These commands read the `failed_jobs` table on the default database connection. `queue:retry` pushes each job back onto the queue connection it failed on (the `connection` column of `failed_jobs`). `queue:retry` with a missing or invalid id prints the usage line and exits with `1`.

<a name="clearing-queues"></a>

## Clearing Queues

`queue:clear` deletes every job of a queue, including delayed ones and jobs being worked on. It does not ask first:

```shell
dotblaze queue:clear                          # the default queue of the default connection
dotblaze queue:clear redis --queue=emails
```

The lock of a deleted [unique job](#unique-jobs) stays until `UniqueFor` passes, and a [batch](#job-batching) that loses jobs never finishes.

<a name="monitoring-queues"></a>

## Monitoring Queues

`queue:monitor` prints the size of queues, and dispatches a `QueueBusy` event for each one with at least `--max` jobs (default 1000). [Schedule](scheduling.md) it and listen to the event to get an alert:

```csharp
Schedule.Command("queue:monitor default,redis:emails --max=100").EveryMinute();

public class AlertOnBusyQueue : Listener<QueueBusy>
{
    public override Task Handle(QueueBusy e) =>
        Notification.Route("mail", "ops@example.com").Notify(new QueueIsBusy { Queue = e.Queue, Size = e.Size });
}
```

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

`Bus.Fake()` records chains and batches, and fakes the queue too:

```csharp
var bus = Bus.Fake();

await importer.Start();

bus.AssertChained(typeof(ProcessPodcast), typeof(OptimizePodcast), typeof(ReleasePodcast));
bus.AssertBatched(b => b.Name == "Import CSV" && b.Jobs.Count == 10);
bus.AssertDispatched<SendReport>();
```

To run queued jobs for real in a test, resolve the `Worker` service and call `RunNext("default")`, which processes one job and returns `false` when the queue is empty. See [Fakes](mocking.md#queue-fake) and [Database Testing](database-testing.md#running-queued-jobs).
