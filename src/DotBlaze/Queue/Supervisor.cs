using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace DotBlaze;

/// <summary>
/// One supervisor of <c>queue:manager</c>, from <c>queue.manager.supervisors</c> in config/queue.json: a group of
/// <c>queue:work</c> processes for some queues on one connection, like a Laravel Horizon supervisor.
/// </summary>
public sealed record SupervisorOptions
{
    public required string Name { get; init; }
    /// <summary>The queue connection; null for <c>queue.default</c>.</summary>
    public string? Connection { get; init; }
    /// <summary>The queues, highest priority first.</summary>
    public string[] Queue { get; init; } = ["default"];
    /// <summary>
    /// <c>auto</c>: each queue gets its own workers, moved between queues by workload. <c>simple</c>: the workers are
    /// split evenly between the queues. <c>off</c>: <see cref="MaxProcesses"/> workers that all work every queue in priority order.
    /// </summary>
    public string Balance { get; init; } = "auto";
    /// <summary>For <c>auto</c>: <c>time</c> weighs queues by the time to clear them (pending jobs × average run time), <c>size</c> by pending jobs.</summary>
    public string AutoScalingStrategy { get; init; } = "time";
    /// <summary>For <c>auto</c>: workers each queue keeps even when it is empty.</summary>
    public int MinProcesses { get; init; } = 1;
    /// <summary>Workers of this supervisor in total.</summary>
    public int MaxProcesses { get; init; } = 1;
    /// <summary>For <c>auto</c>: workers a queue gains or loses per balancing step.</summary>
    public int BalanceMaxShift { get; init; } = 1;
    /// <summary>For <c>auto</c>: seconds between balancing steps.</summary>
    public int BalanceCooldown { get; init; } = 3;
    /// <summary>A worker restarts once it uses this many megabytes (0 = no limit).</summary>
    public int Memory { get; init; } = 512;
    /// <summary>A worker restarts after this many jobs (0 = no limit).</summary>
    public int MaxJobs { get; init; }
    /// <summary>A worker restarts after this many seconds (0 = no limit).</summary>
    public int MaxTime { get; init; }
    /// <summary>Tries for jobs that set none.</summary>
    public int? Tries { get; init; }
    /// <summary>Seconds a job that sets no Timeout may run (must be shorter than the connection's retry_after).</summary>
    public int? Timeout { get; init; }
    /// <summary>Retry delays in seconds for jobs that set none.</summary>
    public int[]? Backoff { get; init; }
    /// <summary>Process priority of the workers, from -20 (highest) to 19 (lowest); raising it (negative) needs root.</summary>
    public int Nice { get; init; }
    /// <summary>Seconds a worker waits when its queues are empty.</summary>
    public int Sleep { get; init; } = 3;

    internal bool Auto => Balance == "auto";

    /// <summary>Read a supervisor; later layers (the environment's) override earlier ones (the defaults) key by key.</summary>
    internal static SupervisorOptions From(string name, params IConfigurationSection[] layers)
    {
        string? Value(string key) => layers.Reverse().Select(l => l[key]).FirstOrDefault(v => v is not null);
        string[]? List(string key)
        {
            foreach (var layer in layers.Reverse())
            {
                var section = layer.GetSection(key);
                if (section.Value is { } single) return [.. single.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
                var items = section.GetChildren().Select(c => c.Value).OfType<string>().ToArray();
                if (items.Length > 0) return items;
            }
            return null;
        }
        int? Number(string key)
        {
            var value = Value(key);
            if (value is null) return null;
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return n;
            throw new InvalidOperationException($"queue.manager supervisor '{name}': \"{key}\" must be a whole number, not \"{value}\".");
        }

        var defaults = new SupervisorOptions { Name = name };
        var options = defaults with
        {
            Connection = Value("connection"),
            Queue = List("queue") ?? defaults.Queue,
            Balance = (Value("balance") ?? defaults.Balance).ToLowerInvariant() switch { "false" => "off", var b => b },
            AutoScalingStrategy = (Value("auto_scaling_strategy") ?? defaults.AutoScalingStrategy).ToLowerInvariant(),
            MinProcesses = Number("min_processes") ?? defaults.MinProcesses,
            MaxProcesses = Number("max_processes") ?? defaults.MaxProcesses,
            BalanceMaxShift = Number("balance_max_shift") ?? defaults.BalanceMaxShift,
            BalanceCooldown = Number("balance_cooldown") ?? defaults.BalanceCooldown,
            Memory = Number("memory") ?? defaults.Memory,
            MaxJobs = Number("max_jobs") ?? 0,
            MaxTime = Number("max_time") ?? 0,
            Tries = Number("tries"),
            Timeout = Number("timeout"),
            Backoff = List("backoff")?.Select(b => int.Parse(b, CultureInfo.InvariantCulture)).ToArray(),
            Nice = Number("nice") ?? 0,
            Sleep = Number("sleep") ?? defaults.Sleep,
        };
        options.Validate();
        return options;
    }

    internal void Validate()
    {
        string? problem =
            Queue.Length == 0 ? "\"queue\" needs at least one queue" :
            Balance is not ("auto" or "simple" or "off") ? $"\"balance\" must be auto, simple, or off, not \"{Balance}\"" :
            AutoScalingStrategy is not ("time" or "size") ? $"\"auto_scaling_strategy\" must be time or size, not \"{AutoScalingStrategy}\"" :
            MaxProcesses < 1 ? "\"max_processes\" must be at least 1" :
            MinProcesses < 0 ? "\"min_processes\" cannot be negative" :
            BalanceMaxShift < 1 ? "\"balance_max_shift\" must be at least 1" :
            BalanceCooldown < 1 ? "\"balance_cooldown\" must be at least 1" :
            Nice is < -20 or > 19 ? "\"nice\" must be between -20 and 19" :
            Balance == "simple" && MaxProcesses < Queue.Length ? $"\"max_processes\" ({MaxProcesses}) must be at least the number of queues ({Queue.Length}) with balance simple" :
            Auto && MaxProcesses < MinProcesses * Queue.Length ? $"\"max_processes\" ({MaxProcesses}) must be at least min_processes × queues ({MinProcesses} × {Queue.Length})" :
            null;
        if (problem is not null) throw new InvalidOperationException($"queue.manager supervisor '{Name}': {problem}.");
    }

    /// <summary>The <c>queue:work</c> arguments for a worker of this supervisor on <paramref name="queues"/>.</summary>
    internal IReadOnlyList<string> WorkerArguments(string queues)
    {
        var args = new List<string> { "queue:work", "--supervised", $"--queue={queues}", $"--sleep={Sleep}", $"--memory={Memory}" };
        if (Connection is not null) args.Add($"--connection={Connection}");
        if (MaxJobs > 0) args.Add($"--max-jobs={MaxJobs}");
        if (MaxTime > 0) args.Add($"--max-time={MaxTime}");
        if (Tries is { } tries) args.Add($"--tries={tries}");
        if (Timeout is { } timeout) args.Add($"--timeout={timeout}");
        if (Backoff is { Length: > 0 } backoff) args.Add($"--backoff={string.Join(',', backoff)}");
        return args;
    }

    /// <summary>
    /// The supervisors to run in <paramref name="environment"/>: <c>queue.manager.supervisors</c>, each overridden by
    /// <c>queue.manager.environments.{environment}.{name}</c>. When the environment has a section, only the supervisors
    /// named there run (like Horizon); otherwise all of them. "local" also matches Development.
    /// </summary>
    internal static List<SupervisorOptions> Load(IConfiguration config, string environment)
    {
        var manager = config.GetSection("queue:manager");
        var defaults = manager.GetSection("supervisors");
        var environments = manager.GetSection("environments");
        var current = environments.GetSection(environment);
        if (!current.Exists() && environment.Equals("Development", StringComparison.OrdinalIgnoreCase)) current = environments.GetSection("local");

        var names = current.Exists()
            ? current.GetChildren().Select(c => c.Key)
            : defaults.GetChildren().Select(c => c.Key);
        return [.. names.Select(name => From(name, defaults.GetSection(name), current.GetSection(name)))];
    }
}

/// <summary>A running <c>queue:work</c> process (or a fake one in tests).</summary>
internal interface IWorkerProcess
{
    int Id { get; }
    DateTimeOffset StartedAt { get; }
    bool HasExited { get; }
    int ExitCode { get; }
    /// <summary>True once <see cref="Stop"/> was called: its exit is expected.</summary>
    bool StopRequested { get; }
    /// <summary>Ask the worker to finish its current job and exit.</summary>
    void Stop();
    void Kill();
}

/// <summary>Spreads a supervisor's workers over its queues.</summary>
internal static class WorkerBalancer
{
    /// <summary>
    /// The workers each queue should have (balance auto): <c>min_processes</c> each, plus the rest of
    /// <c>max_processes</c> shared by workload, but never more than the queue has jobs.
    /// </summary>
    public static int[] Desired(SupervisorOptions options, long[] sizes, double?[] runtimes)
    {
        var n = sizes.Length;
        var desired = Enumerable.Repeat(options.MinProcesses, n).ToArray();
        // Queues without a measured run time count as the average of the others (or 1 ms when none is known).
        var known = runtimes.Where(r => r is > 0).Select(r => r!.Value).ToList();
        var fallback = known.Count > 0 ? known.Average() : 1;
        var weights = sizes.Select((size, i) => options.AutoScalingStrategy == "size" ? size : size * (runtimes[i] is > 0 and var r ? r : fallback)).ToArray();
        var total = weights.Sum();
        var available = options.MaxProcesses - n * options.MinProcesses;
        if (total <= 0 || available <= 0) return desired;

        var shares = weights.Select(w => w / total * available).ToArray();
        var extra = shares.Select(s => (int)Math.Floor(s)).ToArray();
        var left = available - extra.Sum();
        foreach (var i in Enumerable.Range(0, n).Where(i => weights[i] > 0).OrderByDescending(i => shares[i] - extra[i]).Take(left)) extra[i]++;

        for (var i = 0; i < n; i++)
            desired[i] = Math.Max(options.MinProcesses, Math.Min(options.MinProcesses + extra[i], (int)Math.Min(sizes[i], int.MaxValue)));
        return desired;
    }

    /// <summary>Move from <paramref name="current"/> toward <paramref name="desired"/> by at most <paramref name="maxShift"/> per queue, never above <paramref name="maxTotal"/>.</summary>
    public static int[] Step(int[] current, int[] desired, int maxShift, int maxTotal)
    {
        var next = current.ToArray();
        for (var i = 0; i < next.Length; i++)
            if (desired[i] < current[i]) next[i] = current[i] - Math.Min(maxShift, current[i] - desired[i]);
        var room = maxTotal - next.Sum();
        foreach (var i in Enumerable.Range(0, next.Length).Where(i => desired[i] > current[i]).OrderByDescending(i => desired[i] - current[i]))
        {
            var add = Math.Min(Math.Min(maxShift, desired[i] - current[i]), Math.Max(0, room));
            next[i] += add;
            room -= add;
        }
        return next;
    }

    /// <summary>Balance simple: <paramref name="total"/> workers split evenly, the first queues getting the remainder.</summary>
    public static int[] Even(int total, int queues) =>
        [.. Enumerable.Range(0, queues).Select(i => total / queues + (i < total % queues ? 1 : 0))];
}

/// <summary>Starts, balances, and restarts the workers of one supervisor. <see cref="Tick"/> is called about once a second.</summary>
internal sealed class QueueSupervisor
{
    internal sealed class Pool(string queues, string[] queueList, int target)
    {
        public string Queues { get; } = queues;
        public string[] QueueList { get; } = queueList;
        public int Target { get; set; } = target;
        public List<IWorkerProcess> Processes { get; } = [];
        public int Crashes { get; set; }
        public DateTimeOffset RestartAt { get; set; }
        public long? Pending { get; set; }
        public int Active => Processes.Count(p => !p.StopRequested);
    }

    // A worker that fails within this time after starting counts as a crash: restarts back off (1, 2, 4 ... 60 s).
    static readonly TimeSpan CrashWindow = TimeSpan.FromSeconds(10);

    readonly Func<SupervisorOptions, string, IWorkerProcess> start;
    readonly Func<string, Task<long>> size;
    readonly ILogger log;
    readonly Dictionary<string, double> runtimes = [];
    DateTimeOffset nextBalance;
    bool stopping;

    public SupervisorOptions Options { get; }
    public IReadOnlyList<Pool> Pools { get; }

    /// <param name="options">The supervisor's configuration.</param>
    /// <param name="start">Starts a worker for the given queues (comma separated).</param>
    /// <param name="size">Jobs waiting in a queue.</param>
    /// <param name="log">Where scaling and restarts are logged.</param>
    public QueueSupervisor(SupervisorOptions options, Func<SupervisorOptions, string, IWorkerProcess> start, Func<string, Task<long>> size, ILogger log)
    {
        Options = options;
        this.start = start;
        this.size = size;
        this.log = log;
        Pools = options.Balance switch
        {
            "off" => [new Pool(string.Join(',', options.Queue), options.Queue, options.MaxProcesses)],
            "simple" => [.. options.Queue.Zip(WorkerBalancer.Even(options.MaxProcesses, options.Queue.Length), (q, n) => new Pool(q, [q], n))],
            _ => [.. options.Queue.Select(q => new Pool(q, [q], options.MinProcesses))],
        };
    }

    /// <summary>Workers still running, including those finishing their last job.</summary>
    public int Running => Pools.Sum(p => p.Processes.Count(w => !w.HasExited));

    /// <summary>A job finished on <paramref name="queue"/> (reported by a worker): kept as a moving average for balance auto.</summary>
    public void Record(string queue, TimeSpan runtime)
    {
        lock (runtimes)
            runtimes[queue] = runtimes.TryGetValue(queue, out var average) ? average * 0.8 + runtime.TotalMilliseconds * 0.2 : runtime.TotalMilliseconds;
    }

    public double? Runtime(string queue)
    {
        lock (runtimes) return runtimes.TryGetValue(queue, out var ms) ? ms : null;
    }

    public async Task Tick(DateTimeOffset now)
    {
        Reap(now);
        if (stopping) return;
        if (Options.Auto && now >= nextBalance)
        {
            nextBalance = now + TimeSpan.FromSeconds(Options.BalanceCooldown);
            await Balance();
        }
        foreach (var pool in Pools) Scale(pool, now);
    }

    async Task Balance()
    {
        try
        {
            foreach (var pool in Pools) pool.Pending = await size(pool.Queues);
        }
        catch (Exception e)
        {
            log.LogWarning(e, "Supervisor {Supervisor}: could not read the queue sizes; keeping the current workers", Options.Name);
            return;
        }
        var desired = WorkerBalancer.Desired(Options, [.. Pools.Select(p => p.Pending ?? 0)], [.. Pools.Select(p => Runtime(p.Queues))]);
        var next = WorkerBalancer.Step([.. Pools.Select(p => p.Target)], desired, Options.BalanceMaxShift, Options.MaxProcesses);
        for (var i = 0; i < Pools.Count; i++)
        {
            if (next[i] != Pools[i].Target)
                log.LogInformation("Supervisor {Supervisor}: scaling queue {Queue} from {From} to {To} workers ({Pending} pending)",
                    Options.Name, Pools[i].Queues, Pools[i].Target, next[i], Pools[i].Pending);
            Pools[i].Target = next[i];
        }
    }

    void Reap(DateTimeOffset now)
    {
        foreach (var pool in Pools)
            foreach (var worker in pool.Processes.Where(p => p.HasExited).ToList())
            {
                pool.Processes.Remove(worker);
                if (worker.StopRequested) continue;

                var crashed = worker.ExitCode is not (0 or 12) && now - worker.StartedAt < CrashWindow;
                var why = worker.ExitCode switch
                {
                    0 => "reached its job or time limit",
                    12 => "reached its memory limit",
                    _ => $"exited with code {worker.ExitCode}",
                };
                if (crashed)
                {
                    pool.Crashes++;
                    var delay = TimeSpan.FromSeconds(Math.Min(60, Math.Pow(2, pool.Crashes - 1)));
                    pool.RestartAt = now + delay;
                    log.LogError("Supervisor {Supervisor}: worker {Pid} for {Queue} {Why} right after starting; restarting in {Delay:0}s",
                        Options.Name, worker.Id, pool.Queues, why, delay.TotalSeconds);
                }
                else
                {
                    pool.Crashes = 0;
                    log.LogInformation("Supervisor {Supervisor}: worker {Pid} for {Queue} {Why}; starting a new one", Options.Name, worker.Id, pool.Queues, why);
                }
            }
    }

    void Scale(Pool pool, DateTimeOffset now)
    {
        // Scale down: the newest workers finish their current job and exit.
        foreach (var worker in pool.Processes.Where(p => !p.StopRequested).OrderByDescending(p => p.StartedAt).Take(pool.Active - pool.Target).ToList())
            worker.Stop();

        while (pool.Active < pool.Target && now >= pool.RestartAt)
        {
            try { pool.Processes.Add(start(Options, pool.Queues)); }
            catch (Exception e)
            {
                pool.Crashes++;
                pool.RestartAt = now + TimeSpan.FromSeconds(Math.Min(60, Math.Pow(2, pool.Crashes - 1)));
                log.LogError(e, "Supervisor {Supervisor}: could not start a worker for {Queue}", Options.Name, pool.Queues);
                break;
            }
        }
    }

    /// <summary>Ask every worker to finish its current job and exit; <see cref="Tick"/> starts no new ones.</summary>
    public void Stop()
    {
        stopping = true;
        foreach (var worker in Pools.SelectMany(p => p.Processes).Where(w => !w.HasExited)) worker.Stop();
    }

    public void Kill()
    {
        foreach (var worker in Pools.SelectMany(p => p.Processes).Where(w => !w.HasExited)) worker.Kill();
    }
}

/// <summary>The <c>queue:work --supervised</c> side: how a worker talks to <c>queue:manager</c> through its standard streams.</summary>
internal static class SupervisedWorker
{
    /// <summary>Prefix of the line a worker prints after each job: <c>##dotblaze:job {queue}\t{milliseconds}</c>.</summary>
    public const string JobLine = "##dotblaze:job ";

    /// <summary>Stop the worker when the manager writes "stop" or closes its input (also when the manager dies).</summary>
    public static void WatchInput(TextReader input, CancellationTokenSource stop) => _ = Task.Run(async () =>
    {
        try
        {
            while (await input.ReadLineAsync() is { } line)
                if (line.Trim() == "stop") break;
        }
        catch (Exception) { /* no usable input: stop as if it closed */ }
        try { stop.Cancel(); } catch (ObjectDisposedException) { }
    });

    public static Action<string, TimeSpan> Report(TextWriter output) => (queue, runtime) =>
    {
        lock (output) output.WriteLine(JobLine + queue + "\t" + runtime.TotalMilliseconds.ToString("0.###", CultureInfo.InvariantCulture));
    };

    public static bool TryParse(string line, out string queue, out TimeSpan runtime)
    {
        queue = "";
        runtime = default;
        if (!line.StartsWith(JobLine, StringComparison.Ordinal)) return false;
        var parts = line[JobLine.Length..].Split('\t');
        if (parts.Length != 2 || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var ms)) return false;
        queue = parts[0];
        runtime = TimeSpan.FromMilliseconds(ms);
        return true;
    }
}

/// <summary>A <c>queue:work --supervised</c> child process of <c>queue:manager</c>.</summary>
internal sealed class WorkerProcess : IWorkerProcess
{
    readonly System.Diagnostics.Process process;

    public int Id { get; }
    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;
    public bool HasExited => process.HasExited;
    public int ExitCode => process.ExitCode;
    public bool StopRequested { get; private set; }

    WorkerProcess(System.Diagnostics.Process process)
    {
        this.process = process;
        Id = process.Id;
    }

    /// <summary>Start this application again as <c>queue:work</c>: the same executable, or <c>dotnet App.dll</c>.</summary>
    public static WorkerProcess Start(IReadOnlyList<string> arguments, int nice, string label, TextWriter output, Action<string, TimeSpan> jobProcessed, ILogger log)
    {
        var host = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot find the running executable to start workers.");
        var info = new ProcessStartInfo(host)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = Environment.CurrentDirectory,
        };
        if (Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            && System.Reflection.Assembly.GetEntryAssembly()?.Location is { Length: > 0 } entry)
            info.ArgumentList.Add(entry);
        foreach (var argument in arguments) info.ArgumentList.Add(argument);

        var process = new System.Diagnostics.Process { StartInfo = info, EnableRaisingEvents = true };
        process.Start();
        var worker = new WorkerProcess(process);
        var prefix = $"[{label} {process.Id}] ";
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            if (SupervisedWorker.TryParse(e.Data, out var queue, out var runtime)) jobProcessed(queue, runtime);
            else lock (output) output.WriteLine(prefix + e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null) lock (output) output.WriteLine(prefix + e.Data);
        };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        if (nice != 0) SetNice(process, nice, log);
        return worker;
    }

    public void Stop()
    {
        if (StopRequested) return;
        StopRequested = true;
        try
        {
            process.StandardInput.WriteLine("stop");
            process.StandardInput.Close();
        }
        catch (Exception) { /* already exited */ }
    }

    public void Kill()
    {
        StopRequested = true;
        try { process.Kill(entireProcessTree: true); } catch (Exception) { /* already exited */ }
    }

    [DllImport("libc", SetLastError = true)]
    static extern int setpriority(int which, int who, int priority);

    static void SetNice(System.Diagnostics.Process process, int nice, ILogger log)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                process.PriorityClass = nice switch
                {
                    >= 10 => ProcessPriorityClass.Idle,
                    > 0 => ProcessPriorityClass.BelowNormal,
                    <= -10 => ProcessPriorityClass.High,
                    _ => ProcessPriorityClass.AboveNormal,
                };
            else if (setpriority(0 /* PRIO_PROCESS */, process.Id, nice) != 0)
                log.LogWarning("Could not set nice {Nice} on worker {Pid} (error {Error}); a negative nice needs root", nice, process.Id, Marshal.GetLastPInvokeError());
        }
        catch (Exception e)
        {
            log.LogWarning(e, "Could not set nice {Nice} on worker {Pid}", nice, process.Id);
        }
    }
}
