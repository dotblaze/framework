using System.Diagnostics;

namespace DotBlaze;

/// <summary>Limits and defaults for a worker: the options of <c>queue:work</c>, also set per supervisor by <c>queue:manager</c>.</summary>
public sealed record WorkerOptions
{
    /// <summary>Stop once the process uses this many megabytes (0 = no limit). Checked between jobs.</summary>
    public int Memory { get; init; }

    /// <summary>Stop after this many jobs (0 = no limit).</summary>
    public int MaxJobs { get; init; }

    /// <summary>Stop after running this long (null = no limit). Checked between jobs.</summary>
    public TimeSpan? MaxTime { get; init; }

    /// <summary>Tries for jobs that do not override <see cref="Job.Tries"/>.</summary>
    public int? Tries { get; init; }

    /// <summary>Retry delays (seconds) for jobs that do not override <see cref="Job.Backoff"/>.</summary>
    public int[]? Backoff { get; init; }

    /// <summary>Time limit for jobs that do not override <see cref="Job.Timeout"/>.</summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>Stop when <c>queue:restart</c> is run. Only useful when something starts the worker again, so the in-app worker does not.</summary>
    public bool StopOnRestart { get; init; }

    /// <summary>Called after each job with its queue and how long it took (<c>queue:manager</c> uses it to balance workers).</summary>
    public Action<string, TimeSpan>? JobProcessed { get; init; }
}

/// <summary>Why <see cref="Worker.Run"/> returned.</summary>
public enum WorkerStopReason
{
    /// <summary>The stop token fired (Ctrl+C, SIGTERM, or <c>queue:manager</c> scaling down).</summary>
    Stopped,
    /// <summary>Someone ran <c>queue:restart</c>.</summary>
    Restart,
    /// <summary>The queues were empty and <c>stopWhenEmpty</c> was set.</summary>
    Empty,
    MaxJobs,
    MaxTime,
    /// <summary>The memory limit was reached; <c>queue:work</c> exits with code 12, like Laravel.</summary>
    Memory,
}

/// <summary>Queue worker: used by `queue:work` and optionally runs alongside the web app (config queue.worker = true).</summary>
public sealed class Worker(IServiceProvider root, ILogger<Worker> log, AppAssembly app, IConfiguration config)
{
    /// <summary>How long a timed-out job gets to react to its cancelled token before the worker gives up on it.</summary>
    public TimeSpan TimeoutGrace { get; set; } = TimeSpan.FromSeconds(10);

    // Replaceable so tests can observe the exit without ending the test process.
    internal Action<int> Exit { get; set; } = Environment.Exit;

    // Replaceable so tests can simulate a process that uses too much memory.
    internal Func<long> MemoryUsage { get; set; } = () => Environment.WorkingSet;

    /// <summary>Process jobs from <paramref name="queues"/> (in priority order) until <paramref name="stop"/> fires or a limit is reached.</summary>
    /// <param name="queues">Queue names, highest priority first.</param>
    /// <param name="connection">The queue connection; null for <c>queue.default</c>.</param>
    /// <param name="sleep">How long to wait when every queue is empty.</param>
    /// <param name="stop">Stops the worker after the current job.</param>
    /// <param name="stopWhenEmpty">Return once the queues are empty (<c>queue:work --stop-when-empty</c>).</param>
    /// <param name="exitOnStuckJob">
    /// True for `queue:work`: when a job ignores its timeout, mark it failed and end the process so a supervisor
    /// restarts a clean worker. False for the in-app worker, which cannot exit: it logs and moves on while the stuck job keeps running.
    /// </param>
    /// <param name="options">Limits (memory, jobs, time) and defaults (tries, backoff, timeout).</param>
    public async Task<WorkerStopReason> Run(string[] queues, string? connection, TimeSpan sleep, CancellationToken stop,
        bool stopWhenEmpty = false, bool exitOnStuckJob = false, WorkerOptions? options = null)
    {
        options ??= new();
        EnsureTimeoutsFitRetryAfter(connection, options.Timeout);
        var running = Stopwatch.StartNew();
        var jobs = 0;
        var signals = new WorkerSignals(root, log, connection ?? config["queue:default"] ?? "sync", queues);
        while (!stop.IsCancellationRequested)
        {
            await signals.Check();
            if (signals.Restart && options.StopOnRestart)
            {
                log.LogInformation("queue:restart was run; stopping");
                return WorkerStopReason.Restart;
            }
            var processed = false;
            foreach (var queue in queues)
            {
                if (stop.IsCancellationRequested) break;
                if (signals.Paused(queue)) continue;
                var started = Stopwatch.GetTimestamp();
                processed = await RunNext(queue, connection, exitOnStuckJob, stop, options);
                if (!processed) continue;
                jobs++;
                options.JobProcessed?.Invoke(queue, Stopwatch.GetElapsedTime(started));
                break;   // priority: the first queue is drained first
            }

            if (LimitReached(options, jobs, running.Elapsed) is { } reason) return reason;
            if (processed) continue;
            if (stopWhenEmpty) return WorkerStopReason.Empty;
            try { await Task.Delay(sleep, stop); } catch (OperationCanceledException) { }
        }
        return WorkerStopReason.Stopped;
    }

    WorkerStopReason? LimitReached(WorkerOptions options, int jobs, TimeSpan elapsed)
    {
        if (options.MaxJobs > 0 && jobs >= options.MaxJobs)
        {
            log.LogInformation("Processed {Jobs} jobs (max jobs); stopping", jobs);
            return WorkerStopReason.MaxJobs;
        }
        if (options.MaxTime is { } maxTime && elapsed >= maxTime)
        {
            log.LogInformation("Ran for {Seconds:0} seconds (max time); stopping", elapsed.TotalSeconds);
            return WorkerStopReason.MaxTime;
        }
        if (options.Memory > 0 && MemoryUsage() / (1024 * 1024) is var used && used >= options.Memory)
        {
            log.LogWarning("Memory limit reached ({Used} MB of {Limit} MB); stopping", used, options.Memory);
            return WorkerStopReason.Memory;
        }
        return null;
    }

    /// <summary>Process one job from the queue. False if the queue is empty.</summary>
    public async Task<bool> RunNext(string queue, string? connection = null, bool exitOnStuckJob = false, CancellationToken stop = default,
        WorkerOptions? options = null)
    {
        var processed = false;
        await ServiceScope.Run(root, async () =>
        {
            var manager = (QueueManager)ServiceScope.Current.GetRequiredService<IQueue>();
            var driver = manager.Workable(connection);
            var record = await driver.Pop(queue);
            if (record is null) return;
            processed = true;
            await Process(driver, connection ?? manager.DefaultConnection, record, exitOnStuckJob, options ?? new(), stop);
        });
        return processed;
    }

    /// <summary>
    /// A job still running after retry_after is claimed again by another worker, so every Timeout must be shorter.
    /// </summary>
    internal void EnsureTimeoutsFitRetryAfter(string? connection, TimeSpan? defaultTimeout = null)
    {
        var name = connection ?? config["queue:default"] ?? "sync";
        var retryAfter = TimeSpan.FromSeconds(config.GetValue($"queue:connections:{name}:retry_after", 90));
        if (defaultTimeout is { } fallback && fallback + TimeoutGrace >= retryAfter)
            throw new InvalidOperationException(
                $"The worker timeout ({fallback.TotalSeconds:0}s, +{TimeoutGrace.TotalSeconds:0}s grace) must be shorter than retry_after " +
                $"({retryAfter.TotalSeconds:0}s) of queue connection '{name}', otherwise a running job is picked up twice.");
        var tooLong = app.Types(typeof(Job))
            .Where(t => !t.ContainsGenericParameters && t.GetConstructor(Type.EmptyTypes) is not null)
            .Select(t => (Type: t, Timeout: ((Job)Activator.CreateInstance(t)!).Timeout))
            .Where(x => x.Timeout is { } timeout && timeout + TimeoutGrace >= retryAfter)
            .ToList();
        if (tooLong.Count > 0)
            throw new InvalidOperationException(
                $"Job timeout (+{TimeoutGrace.TotalSeconds:0}s grace) must be shorter than retry_after ({retryAfter.TotalSeconds:0}s) " +
                $"of queue connection '{name}', otherwise a running job is picked up twice: " +
                string.Join(", ", tooLong.Select(x => $"{x.Type.Name} ({x.Timeout!.Value.TotalSeconds:0}s)")) + ".");
    }

    async Task Process(IWorkableQueue driver, string connection, ReservedJob record, bool exitOnStuckJob, WorkerOptions options, CancellationToken stop)
    {
        using var context = Context.Scope(null);
        JobSerializer.Envelope? envelope = null;
        Job? job = null;
        var stuck = false;
        var started = Stopwatch.GetTimestamp();
        try
        {
            envelope = JobSerializer.Read(record.Payload);
            Context.Restore(envelope.Meta?.Context);
            Instrumentation.Emit(() => new JobProcessing(envelope.Uuid, envelope.DisplayName, connection, record.Queue, record.Payload, record.Attempts));
            job = JobSerializer.Restore(envelope, record.Attempts);
            // Released too often, or its worker died on the last attempt: do not run it again.
            var tries = MaxTries(envelope, options);
            if (record.Attempts > tries)
                throw new MaxAttemptsExceededException(envelope.DisplayName, tries);
            log.LogInformation("Processing {Job} #{Id} (attempt {Attempt})", envelope.DisplayName, record.Id, record.Attempts);

            // The job's own Timeout wins; jobs without one get the worker's.
            var timeout = job.DeclaresTimeout ? job.Timeout : options.Timeout;

            // Not linked to the worker's stop token: Ctrl+C lets the current job finish, like Laravel.
            using var cancellation = new CancellationTokenSource();
            if (timeout is { } limit) cancellation.CancelAfter(limit);
            job.Cancellation = cancellation.Token;
            Job.SetCurrentCancellation(cancellation.Token);

            var handle = JobRunner.Execute(job);
            if (timeout is { } max && await Task.WhenAny(handle, Task.Delay(max + TimeoutGrace)) != handle)
            {
                stuck = true;
                throw new JobTimeoutException(envelope.DisplayName, max, ignoredCancellation: true);
            }
            try { await handle; }
            catch (OperationCanceledException) when (timeout is { } t && cancellation.IsCancellationRequested)
            {
                throw new JobTimeoutException(envelope.DisplayName, t, ignoredCancellation: false);
            }
            await driver.Delete(record);
            Instrumentation.Emit(() => new JobProcessed(envelope.Uuid, envelope.DisplayName, connection, record.Queue, record.Payload, record.Attempts, Stopwatch.GetElapsedTime(started)));
            await JobRunner.Succeeded(job);
        }
        catch (JobReleasedException released)
        {
            log.LogInformation("Job #{Id} released back onto the queue for {Delay} seconds", record.Id, released.DelaySeconds);
            await driver.Release(record, released.DelaySeconds);
            Instrumentation.Emit(() => new JobReleased(envelope?.Uuid ?? "", envelope?.DisplayName ?? "", connection, record.Queue, record.Payload,
                record.Attempts, released.DelaySeconds, Stopwatch.GetElapsedTime(started), null));
        }
        catch (Exception e)
        {
            // In-app worker: the stuck job keeps running here, so it must not be retried (it would run twice at once).
            await HandleFailure(driver, connection, record, envelope, job, e, options, retry: !(stuck && !exitOnStuckJob), Stopwatch.GetElapsedTime(started));
        }

        if (stuck)
        {
            if (!exitOnStuckJob)
            {
                log.LogCritical("Job #{Id} ignored its timeout and is still running in the background", record.Id);
                return;
            }
            log.LogCritical("Job #{Id} ignored its timeout; stopping this worker so a fresh one can take over", record.Id);
            Exit(1);
        }
    }

    // Jobs dispatched without their own Tries/Backoff (null in the payload) use the worker's, then 1 try and no delay.
    static int MaxTries(JobSerializer.Envelope? envelope, WorkerOptions options) => envelope?.MaxTries ?? options.Tries ?? 1;

    static int[] Backoff(JobSerializer.Envelope? envelope, WorkerOptions options) =>
        envelope?.Backoff is { Length: > 0 } own ? own : options.Backoff is { Length: > 0 } fallback ? fallback : [0];

    // Through Exceptions.Report (Sentry, DontReport, ...); a worker built without the handler just logs.
    Task Exceptions(Exception e, Action<ILogger, LogLevel> write)
    {
        if (root.GetService<ExceptionHandler>() is { } handler) return handler.Report(e, write);
        write(log, LogLevel.Error);
        return Task.CompletedTask;
    }

    async Task HandleFailure(IWorkableQueue driver, string connection, ReservedJob record, JobSerializer.Envelope? envelope, Job? job, Exception e,
        WorkerOptions options, bool retry, TimeSpan duration)
    {
        var name = envelope?.DisplayName ?? "Unknown";
        var maxTries = MaxTries(envelope, options);
        if (retry && envelope is not null && record.Attempts < maxTries && e is not MaxAttemptsExceededException)
        {
            var delays = Backoff(envelope, options);
            var backoff = delays[Math.Min(record.Attempts - 1, delays.Length - 1)];
            await Exceptions(e, (logger, _) => logger.LogWarning(e, "Job #{Id} failed, retrying in {Delay} seconds", record.Id, backoff));
            await driver.Release(record, backoff);
            Instrumentation.Emit(() => new JobReleased(envelope.Uuid, name, connection, record.Queue, record.Payload, record.Attempts, backoff, duration, e));
            return;
        }

        await Exceptions(e, (logger, level) => logger.Log(level, e, "Job #{Id} failed permanently after {Attempts} attempts", record.Id, record.Attempts));
        var uuid = envelope?.Uuid ?? Guid.NewGuid().ToString();
        await ((QueueManager)ServiceScope.Current.GetRequiredService<IQueue>()).Failed().Add(connection, record, uuid, e);
        await driver.Delete(record);
        Instrumentation.Emit(() => new JobFailed(uuid, name, connection, record.Queue, record.Payload, record.Attempts, duration, e));
        if (job is not null)
        {
            try { await job.Failed(e); }
            catch (Exception callback) { log.LogError(callback, "Failed() on job #{Id} threw an exception", record.Id); }
            await JobRunner.FailedForGood(job, uuid, e);
        }
    }
}
