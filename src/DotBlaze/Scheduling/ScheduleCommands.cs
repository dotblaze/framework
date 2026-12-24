namespace DotBlaze;

internal sealed class ScheduleRunCommand(ScheduleRunner runner, ScheduleRegistry registry) : Command
{
    public override string Signature => "schedule:run";
    public override string Description => "Run the scheduled tasks that are due (call it every minute from cron)";

    public override async Task<int> Handle()
    {
        var ran = await runner.RunDue(Date.UtcNow, Out, Stopping);
        if (ran.Count == 0) Line(registry.Events.Count == 0 ? "No tasks are scheduled." : "No scheduled tasks are due to run.");
        return 0;
    }
}

internal sealed class ScheduleWorkCommand(ScheduleRunner runner, ILogger<ScheduleWorkCommand> log) : Command
{
    public override string Signature => "schedule:work";
    public override string Description => "Run the scheduler every minute until stopped (instead of a cron entry)";

    public override async Task<int> Handle()
    {
        Info("Running scheduled tasks every minute. Press Ctrl+C to stop.");
        var output = TextWriter.Synchronized(Out);
        var running = new List<Task>();
        while (!Stopping.IsCancellationRequested)
        {
            var now = Date.UtcNow;
            var next = new DateTimeOffset(now.Ticks - now.Ticks % TimeSpan.TicksPerMinute, TimeSpan.Zero).AddMinutes(1);
            try { await Task.Delay(next - now, Stopping); } catch (OperationCanceledException) { break; }
            // Not awaited: a task that takes longer than a minute must not make the next minute's tasks late.
            running.RemoveAll(t => t.IsCompleted);
            running.Add(Minute(next));
        }
        await Task.WhenAll(running);
        return 0;

        async Task Minute(DateTimeOffset now)
        {
            try { await runner.RunDue(now, output, Stopping); }
            catch (Exception e) { log.LogError(e, "The scheduler failed to run the tasks of {Minute}", now); }
        }
    }
}

internal sealed class ScheduleListCommand(ScheduleRegistry registry) : Command
{
    public override string Signature => "schedule:list";
    public override string Description => "List the scheduled tasks and when they run next";

    public override async Task<int> Handle()
    {
        var events = registry.Events;
        if (events.Count == 0) Line("No tasks are scheduled.");
        if (QueueControl.Shared && await Cache.Has(ScheduleRunner.PausedKey)) Line("The scheduler is paused: run schedule:continue to resume.");
        for (var i = 0; i < events.Count; i++)
        {
            var e = events[i];
            var next = e.NextDue(Date.UtcNow);
            Line($"  [{i}] {e.Expression + (e.RepeatSeconds is { } s ? $" {s}s" : ""),-16} {e.Description ?? e.Summary,-40} next: {(next is { } n ? n.ToString("yyyy-MM-dd HH:mm") + " UTC" : "-")}");
        }
        return 0;
    }
}

internal sealed class SchedulePauseCommand : Command
{
    public override string Signature => "schedule:pause";
    public override string Description => "Run no scheduled tasks until schedule:continue, except those marked EvenWhenPaused";

    public override async Task<int> Handle()
    {
        if (!QueueControl.Shared) { Error(QueueControl.NotShared); return 1; }
        await Cache.Forever(ScheduleRunner.PausedKey, true);
        Info("The scheduler is paused.");
        return 0;
    }
}

internal sealed class ScheduleContinueCommand : Command
{
    public override string Signature => "schedule:continue";
    public override string Description => "Resume the scheduler after schedule:pause";

    public override async Task<int> Handle()
    {
        if (!QueueControl.Shared) { Error(QueueControl.NotShared); return 1; }
        await Cache.Forget(ScheduleRunner.PausedKey);
        Info("The scheduler runs tasks again.");
        return 0;
    }
}

internal sealed class ScheduleInterruptCommand : Command
{
    public override string Signature => "schedule:interrupt";
    public override string Description => "Stop repeating sub-minute tasks for the rest of this minute (run after a deploy)";

    public override async Task<int> Handle()
    {
        if (!QueueControl.Shared) { Error(QueueControl.NotShared); return 1; }
        await Cache.Forever(ScheduleRunner.InterruptKey, Guid.NewGuid().ToString("N"));
        Info("Sub-minute tasks start again in the next minute.");
        return 0;
    }
}

internal sealed class ScheduleTestCommand(ScheduleRunner runner, ScheduleRegistry registry) : Command
{
    public override string Signature => "schedule:test {task : Number from schedule:list, or the task's name}";
    public override string Description => "Run one scheduled task now";

    public override async Task<int> Handle()
    {
        var events = registry.Events;
        var wanted = Argument("task")!;
        var e = int.TryParse(wanted, out var index) && index >= 0 && index < events.Count
            ? events[index]
            : events.FirstOrDefault(x => x.Description == wanted || x.Summary == wanted);
        if (e is null)
        {
            Error($"No scheduled task '{wanted}'. Run schedule:list to see them.");
            return 1;
        }
        await runner.RunNow(e, Out, Stopping);
        return 0;
    }
}

internal sealed class QueuePruneBatchesCommand : Command
{
    public override string Signature => "queue:prune-batches {--hours=24 : Delete finished batches older than this} {--unfinished= : Also delete unfinished batches older than this many hours}";
    public override string Description => "Delete old rows from the job_batches table";

    public override async Task<int> Handle()
    {
        var now = Date.UtcNow;
        var finishedBefore = now.AddHours(-double.Parse(Option("hours") ?? "24", System.Globalization.CultureInfo.InvariantCulture)).ToUnixTimeSeconds();
        var deleted = await DB.Table("job_batches").WhereNotNull("finished_at").Where("finished_at", "<", finishedBefore).Delete();
        if (Option("unfinished") is { Length: > 0 } hours)
        {
            var createdBefore = now.AddHours(-double.Parse(hours, System.Globalization.CultureInfo.InvariantCulture)).ToUnixTimeSeconds();
            deleted += await DB.Table("job_batches").WhereNull("finished_at").Where("created_at", "<", createdBefore).Delete();
        }
        Info($"{deleted} batch(es) deleted.");
        return 0;
    }
}
