using System.Text.Json;

namespace DotBlaze;

/// <summary>What <c>queue:manager</c> writes to storage/framework/queue-manager/{pid}.json for <c>queue:manager:status</c>.</summary>
internal sealed record ManagerStatus(int Pid, string Environment, DateTimeOffset StartedAt, DateTimeOffset UpdatedAt, bool Stopping, List<ManagerStatus.Supervisor> Supervisors)
{
    /// <summary>The machine the manager runs on.</summary>
    public string Host { get; init; } = System.Environment.MachineName;

    const string IndexKey = "queue-manager:index";
    static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Publish the status in the default cache store too, so a dashboard on another server (Horizon) sees this manager when
    /// the store is shared (redis, database). The entry expires shortly after the manager stops updating it.
    /// </summary>
    internal async Task Publish()
    {
        var key = $"queue-manager:{Host}:{Pid}";
        await Cache.Put(key, this, CacheLifetime);
        var index = await Cache.Get<List<string>>(IndexKey) ?? [];
        if (!index.Contains(key))
        {
            index.Add(key);
            await Cache.Put(IndexKey, index, TimeSpan.FromDays(1));
        }
    }

    /// <summary>Running managers: published in the cache (any server) and in this machine's status files.</summary>
    internal static async Task<List<ManagerStatus>> All(IHostEnvironment env)
    {
        var result = Running(env);
        var index = await Cache.Get<List<string>>(IndexKey) ?? [];
        var alive = new List<string>();
        foreach (var key in index)
        {
            if (await Cache.Get<ManagerStatus>(key) is not { } status) continue;
            alive.Add(key);
            if (!result.Any(r => r.Host == status.Host && r.Pid == status.Pid)) result.Add(status);
        }
        if (alive.Count != index.Count) await Cache.Put(IndexKey, alive, TimeSpan.FromDays(1));
        return result;
    }

    public sealed record Supervisor(string Name, string? Connection, string Balance, int MaxProcesses, List<Queue> Queues);
    public sealed record Queue(string Name, int Workers, int Running, long? Pending, double? RuntimeMs);

    internal static string Directory(IHostEnvironment env) => Path.Combine(env.ContentRootPath, "storage", "framework", "queue-manager");
    internal static string TerminateFile(IHostEnvironment env) => Path.Combine(Directory(env), "terminate");

    /// <summary>Status files of managers that are still running; files of dead ones are removed.</summary>
    internal static List<ManagerStatus> Running(IHostEnvironment env)
    {
        var result = new List<ManagerStatus>();
        if (!System.IO.Directory.Exists(Directory(env))) return result;
        foreach (var file in System.IO.Directory.GetFiles(Directory(env), "*.json"))
        {
            ManagerStatus? status = null;
            try { status = JsonSerializer.Deserialize<ManagerStatus>(File.ReadAllText(file), JsonSerializerOptions.Web); }
            catch (Exception) { /* half-written or foreign file */ }
            if (status is not null && IsRunning(status.Pid)) result.Add(status);
            else if (status is not null) TryDelete(file);
        }
        return result;
    }

    static bool IsRunning(int pid)
    {
        try { return !System.Diagnostics.Process.GetProcessById(pid).HasExited; }
        catch (Exception) { return false; }
    }

    internal static void TryDelete(string file)
    {
        try { File.Delete(file); } catch (Exception) { /* gone already */ }
    }
}

/// <summary>
/// Runs and balances <c>queue:work</c> processes for the supervisors in config/queue.json (<c>queue.manager</c>), like Laravel Horizon.
/// </summary>
internal sealed class QueueManagerCommand(IConfiguration config, IHostEnvironment env, Worker worker, ILogger<QueueManagerCommand> log) : Command
{
    public override string Signature => "queue:manager";
    public override string Description => "Start the queue workers configured in queue.manager and balance them";

    public override async Task<int> Handle()
    {
        List<SupervisorOptions> options;
        try
        {
            options = SupervisorOptions.Load(config, env.EnvironmentName);
            if (options.Count == 0)
            {
                Error($"No supervisors for environment '{env.EnvironmentName}': add queue.manager.supervisors to config/queue.json.");
                return 1;
            }
            foreach (var supervisor in options)
            {
                ((QueueManager)ServiceScope.Current.GetRequiredService<IQueue>()).Workable(supervisor.Connection);   // throws for sync
                worker.EnsureTimeoutsFitRetryAfter(supervisor.Connection, supervisor.Timeout is { } t ? TimeSpan.FromSeconds(t) : null);
            }
        }
        catch (InvalidOperationException e)
        {
            Error(e.Message);
            return 1;
        }

        var output = TextWriter.Synchronized(Out);
        var services = ServiceScope.Current;
        var supervisors = options.Select(o =>
        {
            QueueSupervisor? self = null;
            self = new QueueSupervisor(o,
                (supervisor, queues) => WorkerProcess.Start(supervisor.WorkerArguments(queues), supervisor.Nice, $"{supervisor.Name}:{queues}", output,
                    (queue, runtime) => self!.Record(queue, runtime), log),
                queue => QueueSize(services, o.Connection, queue), log);
            return self;
        }).ToList();

        foreach (var s in supervisors)
            Info($"Supervisor {s.Options.Name}: {s.Options.Balance} balance, {(s.Options.Auto ? $"{s.Options.MinProcesses}-" : "")}{s.Options.MaxProcesses} workers " +
                 $"on {s.Options.Connection ?? config["queue:default"]} [{string.Join(", ", s.Options.Queue)}]");
        Info("Queue manager started. Ctrl+C, SIGTERM, or `queue:manager:terminate` stops the workers after their current job.");

        var started = Date.UtcNow;
        var statusFile = Path.Combine(ManagerStatus.Directory(env), $"{Environment.ProcessId}.json");
        var terminate = ManagerStatus.TerminateFile(env);
        var published = DateTimeOffset.MinValue;
        Directory.CreateDirectory(ManagerStatus.Directory(env));
        try
        {
            while (!Stopping.IsCancellationRequested)
            {
                foreach (var supervisor in supervisors) await supervisor.Tick(Date.UtcNow);
                var status = WriteStatus(statusFile, started, supervisors, stopping: false);
                if (Date.UtcNow - published >= TimeSpan.FromSeconds(3))
                {
                    published = Date.UtcNow;
                    try { await status.Publish(); }
                    catch (Exception e) { log.LogDebug(e, "Could not publish the queue manager status to the cache"); }
                }
                if (File.Exists(terminate) && File.GetLastWriteTimeUtc(terminate) > started.UtcDateTime)
                {
                    Info("Terminate requested.");
                    break;
                }
                try { await Task.Delay(TimeSpan.FromSeconds(1), Stopping); } catch (OperationCanceledException) { }
            }

            foreach (var supervisor in supervisors) supervisor.Stop();
            var waiting = System.Diagnostics.Stopwatch.GetTimestamp();
            while (supervisors.Sum(s => s.Running) is var running and > 0)
            {
                if (System.Diagnostics.Stopwatch.GetElapsedTime(waiting) > TimeSpan.FromSeconds(10))
                {
                    Info($"Waiting for {running} worker(s) to finish their current job...");
                    waiting = System.Diagnostics.Stopwatch.GetTimestamp();
                }
                foreach (var supervisor in supervisors) await supervisor.Tick(Date.UtcNow);
                WriteStatus(statusFile, started, supervisors, stopping: true);
                await Task.Delay(TimeSpan.FromMilliseconds(250));
            }
            Info("All workers stopped.");
            return 0;
        }
        finally
        {
            // Normally nothing is left; after an unexpected error, do not leave orphaned workers behind.
            foreach (var supervisor in supervisors) supervisor.Kill();
            ManagerStatus.TryDelete(statusFile);
        }
    }

    static async Task<long> QueueSize(IServiceProvider services, string? connection, string queue)
    {
        long size = 0;
        await ServiceScope.Run(services, async () =>
            size = await ((QueueManager)ServiceScope.Current.GetRequiredService<IQueue>()).Workable(connection).Size(queue));
        return size;
    }

    ManagerStatus WriteStatus(string file, DateTimeOffset started, List<QueueSupervisor> supervisors, bool stopping)
    {
        var status = new ManagerStatus(Environment.ProcessId, env.EnvironmentName, started, Date.UtcNow, stopping,
            [.. supervisors.Select(s => new ManagerStatus.Supervisor(s.Options.Name, s.Options.Connection ?? config["queue:default"], s.Options.Balance, s.Options.MaxProcesses,
                [.. s.Pools.Select(p => new ManagerStatus.Queue(p.Queues, p.Target, p.Processes.Count(w => !w.HasExited), p.Pending, s.Runtime(p.Queues)))]))]);
        try
        {
            var temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(status, JsonSerializerOptions.Web));
            File.Move(temp, file, overwrite: true);
        }
        catch (IOException e) { log.LogDebug(e, "Could not write the queue manager status"); }
        return status;
    }
}

internal sealed class QueueManagerStatusCommand(IHostEnvironment env) : Command
{
    public override string Signature => "queue:manager:status";
    public override string Description => "Show the running queue managers and their workers";

    public override Task<int> Handle()
    {
        var managers = ManagerStatus.Running(env);
        if (managers.Count == 0)
        {
            Info("No queue manager is running.");
            return Task.FromResult(1);
        }
        foreach (var m in managers)
        {
            Info($"Queue manager {m.Pid} ({m.Environment}): {(m.Stopping ? "stopping" : "running")} since {m.StartedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss}");
            foreach (var s in m.Supervisors)
            {
                Info($"  {s.Name}  {s.Connection}  balance {s.Balance}, max {s.MaxProcesses}");
                foreach (var q in s.Queues)
                    Info($"    {q.Name,-24} workers {q.Running}/{q.Workers}" +
                         (q.Pending is { } pending ? $"  pending {pending}" : "") +
                         (q.RuntimeMs is { } ms ? $"  avg {ms:0} ms" : ""));
            }
        }
        return Task.FromResult(0);
    }
}

internal sealed class QueueManagerTerminateCommand(IHostEnvironment env) : Command
{
    public override string Signature => "queue:manager:terminate";
    public override string Description => "Stop the running queue managers after their workers finish the current job (run after a deploy)";

    public override Task<int> Handle()
    {
        Directory.CreateDirectory(ManagerStatus.Directory(env));
        File.WriteAllText(ManagerStatus.TerminateFile(env), Date.UtcNow.ToString("O"));
        File.SetLastWriteTimeUtc(ManagerStatus.TerminateFile(env), Date.UtcNow.UtcDateTime);
        var running = ManagerStatus.Running(env).Count;
        Info(running == 0
            ? "No queue manager is running."
            : $"Asked {running} queue manager(s) to stop. Their process supervisor (systemd, Docker, ...) should start them again with the new code.");
        return Task.FromResult(0);
    }
}
