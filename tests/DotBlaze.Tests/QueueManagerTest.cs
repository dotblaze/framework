using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DotBlaze.Tests;

public class CountJob : Job, IShouldQueue
{
    public required string Key { get; init; }

    public override Task Handle()
    {
        Probe.Record(Key, "ran");
        return Task.CompletedTask;
    }
}

public class SlowJob : Job, IShouldQueue
{
    public required string Key { get; init; }

    public override async Task Handle()
    {
        Probe.Record(Key, "started");
        await Task.Delay(TimeSpan.FromSeconds(10), Cancellation);
    }
}

/// <summary>A worker process that only exits when the test says so.</summary>
internal sealed class FakeWorker(int id, DateTimeOffset startedAt, string queues) : IWorkerProcess
{
    public int Id { get; } = id;
    public string Queues { get; } = queues;
    public DateTimeOffset StartedAt { get; } = startedAt;
    public bool HasExited { get; private set; }
    public int ExitCode { get; private set; }
    public bool StopRequested { get; private set; }
    public void Stop() => StopRequested = true;
    public void Kill() => Exit(137);

    public void Exit(int code)
    {
        HasExited = true;
        ExitCode = code;
    }
}

public class QueueManagerTest
{
    static IConfiguration Config(string json) =>
        new ConfigurationBuilder().AddJsonStream(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json))).Build();

    const string Json = """
        { "queue": { "manager": {
            "supervisors": {
                "supervisor-1": { "connection": "redis", "queue": ["default", "emails"], "balance": "auto", "max_processes": 5, "tries": 3, "backoff": [5, 30], "timeout": 60 },
                "supervisor-2": { "queue": "reports, exports", "balance": false, "max_processes": 2, "nice": 10, "memory": 256 }
            },
            "environments": {
                "production": { "supervisor-1": { "max_processes": 20, "auto_scaling_strategy": "size" }, "supervisor-2": {} },
                "local": { "supervisor-1": { "max_processes": 2 } }
            }
        } } }
        """;

    [Fact]
    public void Supervisors_come_from_config_with_environment_overrides()
    {
        var production = SupervisorOptions.Load(Config(Json), "Production");
        Assert.Equal(["supervisor-1", "supervisor-2"], production.Select(s => s.Name));
        var first = production[0];
        Assert.Equal(("redis", 20, "size", 1, 3, 60), (first.Connection, first.MaxProcesses, first.AutoScalingStrategy, first.MinProcesses, first.Tries, first.Timeout));
        Assert.Equal(["default", "emails"], first.Queue);
        Assert.Equal([5, 30], first.Backoff!);

        var second = production[1];
        Assert.Equal(["reports", "exports"], second.Queue);       // a comma-separated string works too
        Assert.Equal(("off", 10, 256, 512), (second.Balance, second.Nice, second.Memory, first.Memory));

        // "local" matches Development, and only the supervisors it names run.
        var local = Assert.Single(SupervisorOptions.Load(Config(Json), "Development"));
        Assert.Equal(("supervisor-1", 2, "time"), (local.Name, local.MaxProcesses, local.AutoScalingStrategy));

        // An environment without a section runs every supervisor with the defaults.
        Assert.Equal([5, 2], SupervisorOptions.Load(Config(Json), "Staging").Select(s => s.MaxProcesses));
        Assert.Empty(SupervisorOptions.Load(Config("{}"), "Production"));
    }

    [Theory]
    [InlineData("""{ "balance": "fast" }""", "\"balance\" must be auto, simple, or off, not \"fast\"")]
    [InlineData("""{ "auto_scaling_strategy": "jobs" }""", "\"auto_scaling_strategy\" must be time or size, not \"jobs\"")]
    [InlineData("""{ "queue": ["a", "b", "c"], "min_processes": 1, "max_processes": 2 }""", "\"max_processes\" (2) must be at least min_processes × queues (1 × 3)")]
    [InlineData("""{ "queue": ["a", "b"], "balance": "simple", "max_processes": 1 }""", "\"max_processes\" (1) must be at least the number of queues (2) with balance simple")]
    [InlineData("""{ "max_processes": "many" }""", "\"max_processes\" must be a whole number, not \"many\"")]
    [InlineData("""{ "nice": 25 }""", "\"nice\" must be between -20 and 19")]
    public void Invalid_supervisors_are_explained(string supervisor, string problem)
    {
        var config = Config($$"""{ "queue": { "manager": { "supervisors": { "s": {{supervisor}} } } } }""");
        var e = Assert.Throws<InvalidOperationException>(() => SupervisorOptions.Load(config, "Production"));
        Assert.Equal($"queue.manager supervisor 's': {problem}.", e.Message);
    }

    [Fact]
    public void Workers_get_the_supervisor_options_as_arguments()
    {
        var options = SupervisorOptions.Load(Config(Json), "Staging")[0] with { MaxJobs = 100, MaxTime = 3600 };
        Assert.Equal(["queue:work", "--supervised", "--queue=emails", "--sleep=3", "--memory=512", "--connection=redis",
                      "--max-jobs=100", "--max-time=3600", "--tries=3", "--timeout=60", "--backoff=5,30"], options.WorkerArguments("emails"));
    }

    static SupervisorOptions Auto(int min = 1, int max = 10, string strategy = "time") =>
        new() { Name = "s", Queue = ["a", "b"], MinProcesses = min, MaxProcesses = max, AutoScalingStrategy = strategy };

    [Fact]
    public void Auto_balance_shares_workers_by_workload()
    {
        // Time to clear: a = 100 × 10 ms, b = 10 × 900 ms, so b gets most of the 8 spare workers.
        Assert.Equal([2, 8], WorkerBalancer.Desired(Auto(), [100, 10], [10, 900]));
        // By size, a has ten times the jobs; b keeps its minimum worker.
        Assert.Equal([8, 2], WorkerBalancer.Desired(Auto(strategy: "size"), [100, 10], [10, 900]));
        // Never more workers than jobs, and empty queues keep min_processes (which may be 0).
        Assert.Equal([3, 1], WorkerBalancer.Desired(Auto(), [3, 0], [null, null]));
        Assert.Equal([0, 0], WorkerBalancer.Desired(Auto(min: 0), [0, 0], [null, null]));
        // An unmeasured queue counts as the average run time of the others.
        Assert.Equal([5, 5], WorkerBalancer.Desired(Auto(), [50, 50], [200, null]));
    }

    [Fact]
    public void Balancing_moves_a_few_workers_at_a_time_within_the_maximum()
    {
        Assert.Equal([2, 1], WorkerBalancer.Step([1, 1], [9, 1], maxShift: 1, maxTotal: 10));
        Assert.Equal([4, 1], WorkerBalancer.Step([1, 1], [9, 1], maxShift: 3, maxTotal: 10));
        // b shrinks first so a can grow, but never past max_processes.
        Assert.Equal([6, 4], WorkerBalancer.Step([4, 6], [9, 1], maxShift: 2, maxTotal: 10));
        Assert.Equal([3, 3], WorkerBalancer.Step([3, 3], [5, 5], maxShift: 2, maxTotal: 6));
        Assert.Equal([2, 2, 1], WorkerBalancer.Even(5, 3));
    }

    sealed class Harness
    {
        public readonly List<FakeWorker> Started = [];
        public readonly Dictionary<string, long> Sizes = [];
        public DateTimeOffset Now = DateTimeOffset.UnixEpoch;
        public QueueSupervisor Supervisor = null!;

        public Harness(SupervisorOptions options)
        {
            Supervisor = new QueueSupervisor(options, (_, queues) =>
            {
                var worker = new FakeWorker(Started.Count + 1, Now, queues);
                Started.Add(worker);
                return worker;
            }, queue => Task.FromResult(Sizes.GetValueOrDefault(queue)), NullLogger.Instance);
        }

        public async Task Tick(int seconds = 1)
        {
            Now += TimeSpan.FromSeconds(seconds);
            await Supervisor.Tick(Now);
        }

        public IEnumerable<string> Running => Started.Where(w => !w.HasExited && !w.StopRequested).Select(w => w.Queues).Order();
    }

    [Fact]
    public async Task Fixed_balances_start_their_workers()
    {
        var off = new Harness(new SupervisorOptions { Name = "s", Queue = ["high", "low"], Balance = "off", MaxProcesses = 3 });
        await off.Tick();
        Assert.Equal(["high,low", "high,low", "high,low"], off.Running);

        var simple = new Harness(new SupervisorOptions { Name = "s", Queue = ["high", "low"], Balance = "simple", MaxProcesses = 3 });
        await simple.Tick();
        Assert.Equal(["high", "high", "low"], simple.Running);
    }

    [Fact]
    public async Task Auto_balance_scales_up_and_down_with_cooldown()
    {
        var h = new Harness(Auto(max: 6) with { BalanceCooldown = 3, BalanceMaxShift = 2 });
        await h.Tick();
        Assert.Equal(["a", "b"], h.Running);

        h.Sizes["a"] = 100;
        await h.Tick();                                   // within the cooldown: nothing changes
        Assert.Equal(["a", "b"], h.Running);
        await h.Tick(2);
        Assert.Equal(["a", "a", "a", "b"], h.Running);    // +2 per step
        await h.Tick(3);
        Assert.Equal(["a", "a", "a", "a", "a", "b"], h.Running);
        Assert.Equal(5, h.Supervisor.Pools[0].Target);

        h.Sizes["a"] = 0;
        await h.Tick(3);
        Assert.Equal(["a", "a", "a", "b"], h.Running);
        // The newest workers were asked to stop; they keep running until their current job is done.
        Assert.Equal([6, 5], h.Started.Where(w => w.StopRequested).Select(w => w.Id).Order().Reverse());
        Assert.Equal(6, h.Supervisor.Running);
        h.Started[5].Exit(0);
        h.Started[4].Exit(0);
        await h.Tick();
        Assert.Equal(4, h.Supervisor.Running);
        Assert.Equal(6, h.Started.Count);                 // stopped on purpose: not replaced
    }

    [Fact]
    public async Task Workers_that_exit_are_replaced_and_crash_loops_back_off()
    {
        var h = new Harness(new SupervisorOptions { Name = "s", Queue = ["a"], Balance = "off", MaxProcesses = 1 });
        await h.Tick();

        await h.Tick(60);
        h.Started[0].Exit(12);                            // memory limit
        await h.Tick();
        Assert.Equal(2, h.Started.Count);

        h.Started[1].Exit(1);                             // crashed right after starting
        await h.Tick();
        Assert.Equal(2, h.Started.Count);                 // first crash: waits 1 second
        await h.Tick();
        Assert.Equal(3, h.Started.Count);
        h.Started[2].Exit(1);
        await h.Tick();
        await h.Tick();
        Assert.Equal(3, h.Started.Count);                 // second crash: waits 2 seconds
        await h.Tick();
        Assert.Equal(4, h.Started.Count);

        h.Supervisor.Stop();
        Assert.True(h.Started[3].StopRequested);
        h.Started[3].Exit(0);
        await h.Tick();
        Assert.Equal(4, h.Started.Count);                 // stopping: nothing new starts
        Assert.Equal(0, h.Supervisor.Running);
    }

    [Fact]
    public async Task Supervised_workers_report_jobs_and_stop_on_request()
    {
        var output = new StringWriter();
        SupervisedWorker.Report(output)("emails", TimeSpan.FromMilliseconds(12.5));
        Assert.True(SupervisedWorker.TryParse(output.ToString().TrimEnd(), out var queue, out var runtime));
        Assert.Equal(("emails", 12.5), (queue, runtime.TotalMilliseconds));
        Assert.False(SupervisedWorker.TryParse("info: Processing", out _, out _));

        using var stop = new CancellationTokenSource();
        SupervisedWorker.WatchInput(new StringReader("hello\nstop\n"), stop);
        await Task.Delay(Timeout.Infinite, stop.Token).ContinueWith(_ => { });
        using var closed = new CancellationTokenSource();
        SupervisedWorker.WatchInput(new StringReader(""), closed);   // the manager went away
        await Task.Delay(Timeout.Infinite, closed.Token).ContinueWith(_ => { });
        Assert.True(stop.IsCancellationRequested && closed.IsCancellationRequested);

        var h = new Harness(Auto());
        h.Supervisor.Record("a", TimeSpan.FromMilliseconds(100));
        h.Supervisor.Record("a", TimeSpan.FromMilliseconds(200));
        Assert.Equal(120, h.Supervisor.Runtime("a")!.Value, 3);
    }
}

[Collection("database")]
public class WorkerOptionsTest
{
    static string Key() => Guid.NewGuid().ToString("N");

    static Worker Worker(TestApp app) => app.Services.GetRequiredService<Worker>();

    [Fact]
    public async Task Max_jobs_and_memory_stop_the_worker()
    {
        var app = await TestApp.Create();
        var key = Key();
        await app.Run(async () =>
        {
            for (var i = 0; i < 3; i++) await new CountJob { Key = key }.Dispatch();
        });

        var processed = new List<string>();
        var reason = await Worker(app).Run(["default"], null, TimeSpan.Zero, CancellationToken.None,
            options: new WorkerOptions { MaxJobs = 2, JobProcessed = (queue, _) => processed.Add(queue) });
        Assert.Equal(WorkerStopReason.MaxJobs, reason);
        Assert.Equal(["default", "default"], processed);
        Assert.Equal(2, Probe.Of(key).Length);

        var worker = Worker(app);
        worker.MemoryUsage = () => 600L * 1024 * 1024;
        try
        {
            Assert.Equal(WorkerStopReason.Memory, await worker.Run(["default"], null, TimeSpan.Zero, CancellationToken.None,
                options: new WorkerOptions { Memory = 512 }));
            Assert.Equal(3, Probe.Of(key).Length);        // the job finished first
        }
        finally { worker.MemoryUsage = () => Environment.WorkingSet; }

        Assert.Equal(WorkerStopReason.MaxTime, await Worker(app).Run(["default"], null, TimeSpan.FromMilliseconds(10), CancellationToken.None,
            options: new WorkerOptions { MaxTime = TimeSpan.FromMilliseconds(50) }));
    }

    [Fact]
    public async Task Worker_defaults_apply_to_jobs_that_set_none()
    {
        var app = await TestApp.Create();
        var failing = Key();
        var flaky = Key();
        await app.Run(async () =>
        {
            await new AlwaysFailsJob { Key = failing }.Dispatch();
            await new FlakyJob { Key = flaky }.Dispatch();
        });
        var defaults = new WorkerOptions { Tries = 3, Backoff = [0] };

        await Worker(app).Run(["default"], null, TimeSpan.Zero, CancellationToken.None, stopWhenEmpty: true, options: defaults);
        // AlwaysFailsJob sets no Tries: it gets the worker's 3. FlakyJob keeps its own 2.
        Assert.Equal(1, await app.Run(() => DB.Table("failed_jobs").Count()));
        Assert.Equal(["attempt 1", "attempt 2"], Probe.Of(flaky).Order(StringComparer.Ordinal));
        var exception = (string)(await app.Run(() => DB.Table("failed_jobs").Value("exception")))!;
        Assert.Contains("boom", exception);

        // Without worker defaults, a job that sets no Tries runs once.
        var once = Key();
        await app.Run(async () => await new AlwaysFailsJob { Key = once }.Dispatch());
        await Worker(app).Run(["default"], null, TimeSpan.Zero, CancellationToken.None, stopWhenEmpty: true);
        Assert.Equal(2, await app.Run(() => DB.Table("failed_jobs").Count()));
    }

    [Fact]
    public async Task Worker_timeout_applies_to_jobs_without_one()
    {
        var app = await TestApp.Create();
        var key = Key();
        await app.Run(async () => await new SlowJob { Key = key }.Dispatch());

        await Worker(app).Run(["default"], null, TimeSpan.Zero, CancellationToken.None, stopWhenEmpty: true,
            options: new WorkerOptions { Timeout = TimeSpan.FromMilliseconds(100) });
        Assert.Equal(["started"], Probe.Of(key));
        Assert.Contains("exceeded its timeout of 0.1s", (string)(await app.Run(() => DB.Table("failed_jobs").Value("exception")))!);

        var e = Assert.Throws<InvalidOperationException>(() => Worker(app).EnsureTimeoutsFitRetryAfter(null, TimeSpan.FromSeconds(85)));
        Assert.StartsWith("The worker timeout (85s, +10s grace) must be shorter than retry_after (90s)", e.Message);
    }

    [Fact]
    public async Task Jobs_and_listeners_without_tries_leave_them_to_the_worker()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            await new CountJob { Key = Key() }.Dispatch();
            await new FlakyJob { Key = Key() }.Dispatch();
        });
        var payloads = await app.Run(() => DB.Table("jobs").OrderBy("id").Pluck("payload"));
        Assert.Contains("\"maxTries\":null", (string)payloads[0]!);
        Assert.Contains("\"maxTries\":2", (string)payloads[1]!);

        Assert.False(Job.Declares(typeof(QueuedRecordPublished), "Tries", typeof(Listener<>)));
        Assert.True(Job.Declares(typeof(QueuedWithOptions), "Tries", typeof(Listener<>)));
        Assert.False(new CallQueuedListener { Listener = "x", EventType = "y", Payload = default }.DeclaresTries);
    }
}
