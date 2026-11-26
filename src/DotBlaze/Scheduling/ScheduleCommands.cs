namespace DotBlaze;

internal sealed class ScheduleRunCommand(ScheduleRunner runner, ScheduleRegistry registry) : Command
{
    public override string Signature => "schedule:run";
    public override string Description => "Run the scheduled tasks that are due (call it every minute from cron)";

    public override async Task<int> Handle()
    {
        var ran = await runner.RunDue(DateTimeOffset.UtcNow, Out, Stopping);
        if (ran.Count == 0) Line(registry.Events.Count == 0 ? "No tasks are scheduled." : "No scheduled tasks are due to run.");
        return 0;
    }
}

internal sealed class ScheduleWorkCommand(ScheduleRunner runner) : Command
{
    public override string Signature => "schedule:work";
    public override string Description => "Run the scheduler every minute until stopped (instead of a cron entry)";

    public override async Task<int> Handle()
    {
        Info("Running scheduled tasks every minute. Press Ctrl+C to stop.");
        while (!Stopping.IsCancellationRequested)
        {
            var now = DateTimeOffset.UtcNow;
            var next = new DateTimeOffset(now.Ticks - now.Ticks % TimeSpan.TicksPerMinute, TimeSpan.Zero).AddMinutes(1);
            try { await Task.Delay(next - now, Stopping); } catch (OperationCanceledException) { break; }
            await runner.RunDue(next, Out, Stopping);
        }
        return 0;
    }
}

internal sealed class ScheduleListCommand(ScheduleRegistry registry) : Command
{
    public override string Signature => "schedule:list";
    public override string Description => "List the scheduled tasks and when they run next";

    public override Task<int> Handle()
    {
        var events = registry.Events;
        if (events.Count == 0) Line("No tasks are scheduled.");
        for (var i = 0; i < events.Count; i++)
        {
            var e = events[i];
            var next = e.NextDue(DateTimeOffset.UtcNow);
            Line($"  [{i}] {e.Expression,-16} {e.Description ?? e.Summary,-40} next: {(next is { } n ? n.ToString("yyyy-MM-dd HH:mm") + " UTC" : "-")}");
        }
        return Task.FromResult(0);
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
        var now = DateTimeOffset.UtcNow;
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
