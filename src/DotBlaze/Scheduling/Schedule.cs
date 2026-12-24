using System.Diagnostics;

namespace DotBlaze;

/// <summary>
/// Laravel's task scheduler: define recurring tasks in code, and run <c>schedule:run</c> every minute (cron) or
/// <c>schedule:work</c> as a long-running process.
/// <code>
/// Schedule.Command("emails:send --force").DailyAt("13:00");
/// Schedule.Job(new PruneOldReports()).Weekly().OnOneServer();
/// Schedule.Call(() => Cache.Forget("stats")).Hourly().Name("refresh-stats");
/// </code>
/// Define them in a provider's <c>Boot</c> method (the template's <c>routes/console.cs</c>).
/// </summary>
public static class Schedule
{
    static ScheduleRegistry Registry => Facade.Resolve<ScheduleRegistry>();

    /// <summary>A console command with its arguments: <c>"emails:send --force"</c>.</summary>
    public static ScheduledEvent Command(string commandLine) => Registry.Add(new ScheduledEvent(ScheduledKind.Command, commandLine) { Command = commandLine });

    /// <summary>Dispatch a job (to the queue, if it is <c>IShouldQueue</c>).</summary>
    public static ScheduledEvent Job(Job job, string? queue = null, string? connection = null) =>
        Registry.Add(new ScheduledEvent(ScheduledKind.Job, job.GetType().Name)
        {
            JobPayload = JobSerializer.Serialize(job), JobQueue = queue, JobConnection = connection,
        });

    /// <summary>Run code. Give it a <see cref="ScheduledEvent.Name"/> to use WithoutOverlapping or OnOneServer.</summary>
    public static ScheduledEvent Call(Func<Task> callback) => Registry.Add(new ScheduledEvent(ScheduledKind.Callback, "Closure") { Callback = callback });
    public static ScheduledEvent Call(Action callback) => Call(() => { callback(); return Task.CompletedTask; });

    /// <summary>
    /// Give several tasks the same settings: <c>Schedule.Group(e => e.Daily().OnOneServer(), () => { Schedule.Command("a"); Schedule.Command("b"); })</c>.
    /// A task can still override them. Groups can be nested.
    /// </summary>
    public static void Group(Action<ScheduledEvent> settings, Action tasks) => Registry.Group(settings, tasks);

    /// <summary>Every scheduled event, in the order they were defined.</summary>
    public static IReadOnlyList<ScheduledEvent> Events => Registry.Events;
}

public enum ScheduledKind { Command, Job, Callback }

/// <summary>A scheduled task, with Laravel's frequency, constraint, and hook methods.</summary>
public sealed class ScheduledEvent
{
    internal ScheduledEvent(ScheduledKind kind, string summary)
    {
        Kind = kind;
        Summary = summary;
    }

    public ScheduledKind Kind { get; }
    /// <summary>What runs: the command line, the job class, or "Closure".</summary>
    public string Summary { get; }
    public string? Description { get; private set; }
    public string Expression => $"{minute} {hour} {dayOfMonth} {month} {dayOfWeek}";

    internal string? Command { get; init; }
    internal string? JobPayload { get; init; }
    internal string? JobQueue { get; init; }
    internal string? JobConnection { get; init; }
    internal Func<Task>? Callback { get; init; }

    string minute = "*", hour = "*", dayOfMonth = "*", month = "*", dayOfWeek = "*";
    internal TimeZoneInfo? TimeZone { get; private set; }
    readonly List<Func<Task<bool>>> filters = [], rejects = [];
    readonly List<Func<Task>> before = [], after = [], success = [];
    readonly List<Func<Exception, Task>> failure = [];
    readonly List<(string Path, bool Append)> outputFiles = [];
    readonly List<(object To, bool OnlyOnFailure, bool OnlyIfNotEmpty)> outputMails = [];
    /// <summary>Seconds between runs within a minute the task is due in; null for once per minute.</summary>
    internal int? RepeatSeconds { get; private set; }
    internal bool RunsWhenPaused { get; private set; }
    internal int? OverlapMinutes { get; private set; }
    internal bool OneServer { get; private set; }
    internal bool Background { get; private set; }
    internal string[]? OnlyEnvironments { get; private set; }

    // ---- frequencies ----

    /// <summary>A cron expression: minute hour day-of-month month day-of-week.</summary>
    public ScheduledEvent Cron(string expression)
    {
        var parts = expression.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 5) throw new ArgumentException($"A cron expression has 5 fields: '{expression}'.", nameof(expression));
        _ = CronExpression.Parse(expression);   // validate now, not at 3 a.m.
        (minute, hour, dayOfMonth, month, dayOfWeek) = (parts[0], parts[1], parts[2], parts[3], parts[4]);
        return this;
    }

    /// <summary>Every second. The scheduler process stays running for the whole minute, so keep the task short or use a queued job.</summary>
    public ScheduledEvent EverySecond() => Repeat(1);
    /// <inheritdoc cref="EverySecond"/>
    public ScheduledEvent EveryTwoSeconds() => Repeat(2);
    /// <inheritdoc cref="EverySecond"/>
    public ScheduledEvent EveryFiveSeconds() => Repeat(5);
    /// <inheritdoc cref="EverySecond"/>
    public ScheduledEvent EveryTenSeconds() => Repeat(10);
    /// <inheritdoc cref="EverySecond"/>
    public ScheduledEvent EveryFifteenSeconds() => Repeat(15);
    /// <inheritdoc cref="EverySecond"/>
    public ScheduledEvent EveryTwentySeconds() => Repeat(20);
    /// <inheritdoc cref="EverySecond"/>
    public ScheduledEvent EveryThirtySeconds() => Repeat(30);
    ScheduledEvent Repeat(int seconds) { RepeatSeconds = seconds; return this; }

    public ScheduledEvent EveryMinute() => Minutes("*");
    public ScheduledEvent EveryTwoMinutes() => Minutes("*/2");
    public ScheduledEvent EveryThreeMinutes() => Minutes("*/3");
    public ScheduledEvent EveryFourMinutes() => Minutes("*/4");
    public ScheduledEvent EveryFiveMinutes() => Minutes("*/5");
    public ScheduledEvent EveryTenMinutes() => Minutes("*/10");
    public ScheduledEvent EveryFifteenMinutes() => Minutes("*/15");
    public ScheduledEvent EveryThirtyMinutes() => Minutes("0,30");
    public ScheduledEvent Hourly() => Minutes("0");
    public ScheduledEvent HourlyAt(int minuteOfHour) => Minutes(minuteOfHour.ToString());
    public ScheduledEvent EveryTwoHours(int atMinute = 0) => Minutes(atMinute.ToString()).Hours("*/2");
    public ScheduledEvent EveryThreeHours(int atMinute = 0) => Minutes(atMinute.ToString()).Hours("*/3");
    public ScheduledEvent EveryFourHours(int atMinute = 0) => Minutes(atMinute.ToString()).Hours("*/4");
    public ScheduledEvent EverySixHours(int atMinute = 0) => Minutes(atMinute.ToString()).Hours("*/6");
    public ScheduledEvent Daily() => DailyAt("00:00");

    /// <summary>Every day at a time: <c>DailyAt("13:30")</c>.</summary>
    public ScheduledEvent DailyAt(string time) => At(time);
    public ScheduledEvent TwiceDaily(int first = 1, int second = 13, int atMinute = 0) => Minutes(atMinute.ToString()).Hours($"{first},{second}");
    public ScheduledEvent Weekly() => DailyAt("00:00").Days(DayOfWeek.Sunday);
    public ScheduledEvent WeeklyOn(DayOfWeek day, string time = "00:00") => DailyAt(time).Days(day);
    public ScheduledEvent Monthly() => MonthlyOn(1);
    public ScheduledEvent MonthlyOn(int day = 1, string time = "00:00")
    {
        dayOfMonth = day.ToString();
        return At(time);
    }
    public ScheduledEvent LastDayOfMonth(string time = "00:00")
    {
        dayOfMonth = "L";
        return At(time);
    }
    public ScheduledEvent Quarterly()
    {
        month = "1,4,7,10";
        return MonthlyOn(1);
    }
    public ScheduledEvent Yearly()
    {
        month = "1";
        return MonthlyOn(1);
    }

    /// <summary>Set the time of day of a daily/weekly/monthly schedule: <c>"8:00"</c>.</summary>
    public ScheduledEvent At(string time)
    {
        var parts = time.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var h) || !int.TryParse(parts[1], out var m) || h is < 0 or > 23 || m is < 0 or > 59)
            throw new ArgumentException($"A time looks like \"13:30\", not \"{time}\".", nameof(time));
        hour = h.ToString();
        minute = m.ToString();
        return this;
    }

    // ---- day constraints ----

    public ScheduledEvent Weekdays() => DayRange("1-5");
    public ScheduledEvent Weekends() => DayRange("0,6");
    public ScheduledEvent Mondays() => Days(DayOfWeek.Monday);
    public ScheduledEvent Tuesdays() => Days(DayOfWeek.Tuesday);
    public ScheduledEvent Wednesdays() => Days(DayOfWeek.Wednesday);
    public ScheduledEvent Thursdays() => Days(DayOfWeek.Thursday);
    public ScheduledEvent Fridays() => Days(DayOfWeek.Friday);
    public ScheduledEvent Saturdays() => Days(DayOfWeek.Saturday);
    public ScheduledEvent Sundays() => Days(DayOfWeek.Sunday);
    public ScheduledEvent Days(params DayOfWeek[] days) => DayRange(string.Join(",", days.Select(d => (int)d)));

    /// <summary>Evaluate the schedule in this time zone (default: <c>app.timezone</c>, else UTC): <c>Timezone("Asia/Jakarta")</c>.</summary>
    public ScheduledEvent Timezone(string id)
    {
        TimeZone = TimeZoneInfo.FindSystemTimeZoneById(id);
        return this;
    }

    // ---- conditions ----

    /// <summary>Only run when the condition is true.</summary>
    public ScheduledEvent When(Func<bool> condition) => When(() => Task.FromResult(condition()));
    public ScheduledEvent When(Func<Task<bool>> condition) { filters.Add(condition); return this; }

    /// <summary>Do not run when the condition is true.</summary>
    public ScheduledEvent Skip(Func<bool> condition) => Skip(() => Task.FromResult(condition()));
    public ScheduledEvent Skip(Func<Task<bool>> condition) { rejects.Add(condition); return this; }

    /// <summary>Only between two times of day (inclusive), e.g. <c>Between("8:00", "17:00")</c>; may cross midnight.</summary>
    public ScheduledEvent Between(string start, string end) => When(() => InWindow(start, end));
    public ScheduledEvent UnlessBetween(string start, string end) => Skip(() => InWindow(start, end));

    /// <summary>Only in these environments (<c>ASPNETCORE_ENVIRONMENT</c>).</summary>
    public ScheduledEvent Environments(params string[] environments) { OnlyEnvironments = environments; return this; }

    // ---- overlapping and servers ----

    /// <summary>Skip a run while the previous one is still going (a cache lock, released after <paramref name="expiresAfterMinutes"/> at the latest).</summary>
    public ScheduledEvent WithoutOverlapping(int expiresAfterMinutes = 1440) { OverlapMinutes = expiresAfterMinutes; return this; }

    /// <summary>Run on only one server per due time, when several run <c>schedule:run</c> (needs a shared cache store such as redis).</summary>
    public ScheduledEvent OnOneServer() { OneServer = true; return this; }

    /// <summary>Start the task without waiting for it, so the next due task does not wait.</summary>
    public ScheduledEvent RunInBackground() { Background = true; return this; }

    /// <summary>Run also while the scheduler is paused with <c>schedule:pause</c>.</summary>
    public ScheduledEvent EvenWhenPaused() { RunsWhenPaused = true; return this; }

    // ---- output (commands only) ----

    /// <summary>Write the command's output to a file, replacing it on every run. A relative path starts at the application's folder.</summary>
    public ScheduledEvent SendOutputTo(string path) => Output(() => outputFiles.Add((path, false)));
    /// <summary>Add the command's output to the end of a file.</summary>
    public ScheduledEvent AppendOutputTo(string path) => Output(() => outputFiles.Add((path, true)));
    /// <summary>Mail the command's output, to an address or a list of them.</summary>
    public ScheduledEvent EmailOutputTo(object to, bool onlyIfNotEmpty = false) => Output(() => outputMails.Add((to, false, onlyIfNotEmpty)));
    /// <summary>Mail the command's output only when it fails.</summary>
    public ScheduledEvent EmailOutputOnFailure(object to) => Output(() => outputMails.Add((to, true, false)));

    ScheduledEvent Output(Action add)
    {
        // In a group the settings apply to jobs and closures too, so say which task is wrong.
        if (Kind != ScheduledKind.Command) throw new InvalidOperationException($"Only scheduled commands have output; [{Summary}] is a {Kind.ToString().ToLowerInvariant()}.");
        add();
        return this;
    }

    // ---- description and hooks ----

    /// <summary>A name for the task: shown by <c>schedule:list</c>, and the lock name for closures.</summary>
    public ScheduledEvent Name(string description) { Description = description; return this; }
    public ScheduledEvent Before(Func<Task> callback) { before.Add(callback); return this; }
    public ScheduledEvent After(Func<Task> callback) { after.Add(callback); return this; }
    public ScheduledEvent OnSuccess(Func<Task> callback) { success.Add(callback); return this; }
    public ScheduledEvent OnFailure(Func<Exception, Task> callback) { failure.Add(callback); return this; }

    /// <summary>Request a URL before the task runs, for example at a monitoring service. A failing request does not stop the task.</summary>
    public ScheduledEvent PingBefore(string url) => Before(() => Ping(url));
    /// <summary>Request a URL after the task ran, whatever the outcome.</summary>
    public ScheduledEvent ThenPing(string url) => After(() => Ping(url));
    public ScheduledEvent PingOnSuccess(string url) => OnSuccess(() => Ping(url));
    public ScheduledEvent PingOnFailure(string url) => OnFailure(_ => Ping(url));

    async Task Ping(string url)
    {
        try { (await Http.Timeout(10).Get(url)).Throw(); }
        catch (Exception e)
        {
            await ServiceScope.Current.GetRequiredService<ExceptionHandler>()
                .Report(e, (logger, _) => logger.LogWarning(e, "Scheduled task [{Task}] could not ping its URL", Description ?? Summary));
        }
    }

    // ---- evaluation ----

    internal string MutexName => Kind == ScheduledKind.Callback
        ? Description ?? throw new InvalidOperationException("A scheduled closure needs .Name(...) to use WithoutOverlapping or OnOneServer.")
        : $"{Kind}:{Description ?? Summary}";

    internal DateTime LocalTime(DateTimeOffset utc) => TimeZoneInfo.ConvertTime(utc, TimeZone ?? TimeZoneInfo.Utc).DateTime;

    /// <summary>Is the task due in the minute containing <paramref name="now"/>?</summary>
    public bool IsDue(DateTimeOffset now) => CronExpression.Parse(Expression).Matches(LocalTime(now));

    /// <summary>The next time the task is due after <paramref name="after"/> (within a year), in UTC.</summary>
    public DateTimeOffset? NextDue(DateTimeOffset after)
    {
        var cron = CronExpression.Parse(Expression);
        var t = new DateTimeOffset(after.UtcDateTime.Ticks - after.UtcDateTime.Ticks % TimeSpan.TicksPerMinute, TimeSpan.Zero).AddMinutes(1);
        for (var i = 0; i < 366 * 24 * 60; i++, t = t.AddMinutes(1))
            if (cron.Matches(LocalTime(t))) return t;
        return null;
    }

    internal async Task<bool> FiltersPass(string environment)
    {
        if (OnlyEnvironments is { } envs && !envs.Contains(environment, StringComparer.OrdinalIgnoreCase)) return false;
        foreach (var filter in filters) if (!await filter()) return false;
        foreach (var reject in rejects) if (await reject()) return false;
        return true;
    }

    internal async Task Run(IServiceProvider services, TextWriter output, CancellationToken stopping)
    {
        foreach (var hook in before) await hook();
        try
        {
            switch (Kind)
            {
                case ScheduledKind.Command:
                    await RunCommand(services, output, stopping);
                    break;
                case ScheduledKind.Job:
                    var job = JobSerializer.Restore(JobSerializer.Read(JobPayload!), attempts: 1);
                    var pending = job.Dispatch();
                    if (JobQueue is not null) _ = pending.OnQueue(JobQueue);
                    if (JobConnection is not null) _ = pending.OnConnection(JobConnection);
                    await pending;
                    break;
                default:
                    await Callback!();
                    break;
            }
            foreach (var hook in success) await hook();
        }
        catch (Exception e)
        {
            foreach (var hook in failure) await hook(e);
            throw;
        }
        finally
        {
            foreach (var hook in after) await hook();
        }
    }

    async Task RunCommand(IServiceProvider services, TextWriter output, CancellationToken stopping)
    {
        var captured = outputFiles.Count + outputMails.Count > 0 ? new StringWriter() : null;
        var writer = captured is null ? output : TextWriter.Synchronized(captured);
        var failed = true;
        try
        {
            var code = await Commands.Call(services, Commands.Split(Command!), writer, writer, stopping);
            if (code != 0) throw new InvalidOperationException($"Command \"{Command}\" exited with code {code}.");
            failed = false;
        }
        finally
        {
            if (captured is not null)
            {
                var text = captured.ToString();
                output.Write(text);
                await Deliver(services, text, failed);
            }
        }
    }

    async Task Deliver(IServiceProvider services, string text, bool failed)
    {
        // A full disk or a mail server that is down must not hide how the command itself ended.
        try
        {
            foreach (var (path, append) in outputFiles)
            {
                var file = Path.Combine(services.GetRequiredService<IHostEnvironment>().ContentRootPath, path);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                if (append) await File.AppendAllTextAsync(file, text); else await File.WriteAllTextAsync(file, text);
            }
            foreach (var (to, onlyOnFailure, onlyIfNotEmpty) in outputMails)
            {
                if ((onlyOnFailure && !failed) || (onlyIfNotEmpty && string.IsNullOrWhiteSpace(text))) continue;
                var message = new MailMessage().Subject($"Scheduled task {(failed ? "failed" : "output")}: {Description ?? Summary}")
                    .Text(string.IsNullOrWhiteSpace(text) ? "(no output)" : text);
                await Facade.Resolve<IMailer>().SendMessage(message, new MailRecipients([.. MailAddress.From(to)], [], []));
            }
        }
        catch (Exception e)
        {
            await services.GetRequiredService<ExceptionHandler>()
                .Report(e, (logger, level) => logger.Log(level, e, "The output of scheduled task [{Task}] could not be delivered", Description ?? Summary));
        }
    }

    ScheduledEvent Minutes(string value) { minute = value; return this; }
    ScheduledEvent Hours(string value) { hour = value; return this; }
    ScheduledEvent DayRange(string value) { dayOfWeek = value; return this; }

    bool InWindow(string start, string end)
    {
        static TimeSpan Parse(string time) => TimeSpan.Parse(time.Length <= 5 ? time : time[..5], System.Globalization.CultureInfo.InvariantCulture);
        var now = LocalTime(Date.UtcNow).TimeOfDay;
        var (from, to) = (Parse(start), Parse(end));
        return from <= to ? now >= from && now <= to : now >= from || now <= to;
    }
}

/// <summary>The application's scheduled events (singleton), filled while providers boot.</summary>
internal sealed class ScheduleRegistry
{
    readonly List<ScheduledEvent> events = [];
    public IReadOnlyList<ScheduledEvent> Events { get { lock (events) return [.. events]; } }

    // The settings of the groups being defined, outermost first.
    readonly List<Action<ScheduledEvent>> groups = [];

    internal void Group(Action<ScheduledEvent> settings, Action tasks)
    {
        groups.Add(settings);
        try { tasks(); }
        finally { groups.RemoveAt(groups.Count - 1); }
    }

    internal ScheduledEvent Add(ScheduledEvent e)
    {
        foreach (var settings in groups) settings(e);
        lock (events) events.Add(e);
        return e;
    }
}

/// <summary>Runs the events that are due. Used by <c>schedule:run</c>, <c>schedule:work</c>, and tests.</summary>
internal sealed class ScheduleRunner(IServiceProvider services, ScheduleRegistry registry, IHostEnvironment environment, IConfiguration config)
{
    internal const string PausedKey = "schedule:paused", InterruptKey = "schedule:interrupt";

    // Replaceable so tests do not have to wait.
    internal Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = Task.Delay;

    /// <summary>
    /// Run every event due in the minute of <paramref name="now"/>. Returns the events that ran. With events that repeat
    /// within the minute (<see cref="ScheduledEvent.EverySecond"/>), it returns when the minute is over.
    /// </summary>
    public async Task<List<ScheduledEvent>> RunDue(DateTimeOffset now, TextWriter? output = null, CancellationToken stopping = default)
    {
        output ??= TextWriter.Null;
        var ran = new List<ScheduledEvent>();
        var background = new List<Task>();
        var due = registry.Events.Where(e => { ApplyDefaultTimezone(e); return e.IsDue(now); }).ToList();
        var minute = new DateTimeOffset(now.UtcTicks - now.UtcTicks % TimeSpan.TicksPerMinute, TimeSpan.Zero);
        string? interrupt = null;
        var repeating = due.Where(e => e.RepeatSeconds is not null).ToList();
        if (repeating.Count > 0) interrupt = await Signal();

        var paused = await Paused();
        foreach (var e in due) await Start(e, minute, paused);

        // The rest of the minute, for events that run more than once in it. The clock decides which run is next, so a run
        // that takes too long makes later ones drop out instead of piling up.
        for (var last = Date.UtcNow; repeating.Count > 0 && !stopping.IsCancellationRequested;)
        {
            var from = last > minute ? last : minute;
            var next = repeating.Min(e => NextRepeat(e, minute, from));
            if (next >= minute.AddMinutes(1)) break;
            if (next > Date.UtcNow)
            {
                try { await Delay(next - Date.UtcNow, stopping); } catch (OperationCanceledException) { break; }
            }
            if (await Signal() is { } id && id != interrupt) { output.WriteLine("  Interrupted."); break; }
            paused = await Paused();
            foreach (var e in repeating.Where(e => NextRepeat(e, minute, from) == next)) await Start(e, next, paused);
            background.RemoveAll(t => t.IsCompletedSuccessfully);
            var clock = Date.UtcNow;
            last = clock > next ? clock : next;
        }
        await Task.WhenAll(background);
        return ran;

        async Task Start(ScheduledEvent e, DateTimeOffset at, bool isPaused)
        {
            if (isPaused && !e.RunsWhenPaused) return;
            var started = false;
            await ServiceScope.Run(services, async () =>
            {
                if (!await e.FiltersPass(environment.EnvironmentName)) return;
                if (e.OneServer && !await Cache.Add($"schedule-server:{e.MutexName}:{at.UtcDateTime.ToString(e.RepeatSeconds is null ? "yyyyMMddHHmm" : "yyyyMMddHHmmss")}", true, TimeSpan.FromHours(1))) return;
                started = true;
            });
            if (!started) return;
            if (!ran.Contains(e)) ran.Add(e);
            var task = RunOne(e, output, stopping);
            if (e.Background) background.Add(task); else await task;
        }
    }

    static DateTimeOffset NextRepeat(ScheduledEvent e, DateTimeOffset minute, DateTimeOffset after) =>
        minute.AddSeconds((Math.Floor((after - minute).TotalSeconds / e.RepeatSeconds!.Value) + 1) * e.RepeatSeconds.Value);

    // A cache that is down must not stop the scheduler.
    async Task<bool> Paused() => await Read(PausedKey, () => Cache.Has(PausedKey));
    async Task<string?> Signal() => await Read(InterruptKey, () => Cache.Get<string>(InterruptKey));

    async Task<T?> Read<T>(string key, Func<Task<T?>> read)
    {
        T? result = default;
        try { await ServiceScope.Run(services, async () => result = await read()); }
        catch (Exception e) { services.GetRequiredService<ILogger<ScheduleRunner>>().LogWarning(e, "The scheduler cannot read {Key} from the cache", key); }
        return result;
    }

    /// <summary>Run one event now, whether or not it is due (<c>schedule:test</c>).</summary>
    public Task RunNow(ScheduledEvent e, TextWriter? output = null, CancellationToken stopping = default) =>
        RunOne(e, output ?? TextWriter.Null, stopping);

    async Task RunOne(ScheduledEvent e, TextWriter output, CancellationToken stopping)
    {
        var label = e.Description ?? e.Summary;
        var timer = Stopwatch.StartNew();
        await ServiceScope.Run(services, async () =>
        {
            CacheLock? overlap = null;
            if (e.OverlapMinutes is { } minutes)
            {
                overlap = Cache.Lock("schedule-overlap:" + e.MutexName, TimeSpan.FromMinutes(minutes));
                if (!await overlap.Get())
                {
                    output.WriteLine($"  Skipping [{label}]: the previous run is still going.");
                    return;
                }
            }
            try
            {
                output.WriteLine($"  Running [{label}]");
                await e.Run(ServiceScope.Current, output, stopping);
                output.WriteLine($"  Done [{label}] in {timer.ElapsedMilliseconds}ms");
                Instrumentation.Emit(() => new ScheduledTaskFinished(label, e.Expression, timer.Elapsed, null));
            }
            catch (Exception ex)
            {
                Instrumentation.Emit(() => new ScheduledTaskFinished(label, e.Expression, timer.Elapsed, ex));
                // One failing task must not stop the others.
                await services.GetRequiredService<ExceptionHandler>().Report(ex, (logger, level) => logger.Log(level, ex, "Scheduled task [{Task}] failed", label));
                output.WriteLine($"  Failed [{label}]: {ex.Message}");
            }
            finally
            {
                if (overlap is not null) await overlap.Release();
            }
        });
    }

    void ApplyDefaultTimezone(ScheduledEvent e)
    {
        if (e.TimeZone is null && config["app:timezone"] is { Length: > 0 } zone && zone != "UTC") e.Timezone(zone);
    }
}
