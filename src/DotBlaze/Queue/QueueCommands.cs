namespace DotBlaze;

internal static class QueueTargets
{
    /// <summary>"redis:emails" or "emails" (on the default connection). A prefix counts only when it is a configured connection.</summary>
    public static (string Connection, string Queue) Parse(string value, IConfiguration config)
    {
        var fallback = config["queue:default"] ?? "sync";
        return value.Split(':', 2) is [var connection, { Length: > 0 } queue] && (connection == fallback || config.GetSection($"queue:connections:{connection}").Exists())
            ? (connection, queue) : (fallback, value);
    }

    public static QueueManager Manager => (QueueManager)ServiceScope.Current.GetRequiredService<IQueue>();
}

internal sealed class QueueRestartCommand : Command
{
    public override string Signature => "queue:restart";
    public override string Description => "Stop every queue:work process after its current job, so that its supervisor starts it with the new code";

    public override async Task<int> Handle()
    {
        if (!QueueControl.Shared) { Error(QueueControl.NotShared); return 1; }
        await QueueControl.Restart();
        Info("Workers stop after their current job.");
        return 0;
    }
}

internal sealed class QueuePauseCommand(IConfiguration config) : Command
{
    public override string Signature => "queue:pause {queue? : Queue, or connection:queue} {--all : Every queue of every connection} {--for= : Resume by itself after this many seconds}";
    public override string Description => "Let workers finish their current job, but take no new ones from a queue";

    public override async Task<int> Handle()
    {
        if (!QueueControl.Shared) { Error(QueueControl.NotShared); return 1; }
        if (Flag("all") == Argument("queue") is not null) { Error("Name a queue, or pass --all."); return 1; }
        TimeSpan? duration = null;
        if (Option("for") is { } text)
        {
            if (!int.TryParse(text, out var seconds) || seconds <= 0) { Error("--for is a number of seconds."); return 1; }
            duration = TimeSpan.FromSeconds(seconds);
        }
        if (Flag("all"))
        {
            await QueueControl.PauseAll(duration);
            Info("All queues are paused.");
            return 0;
        }
        var (connection, queue) = QueueTargets.Parse(Argument("queue")!, config);
        await QueueControl.Pause(connection, queue, duration);
        Info($"Queue [{connection}:{queue}] is paused.");
        return 0;
    }
}

internal sealed class QueueContinueCommand(IConfiguration config) : Command
{
    public override string Signature => "queue:continue {queue? : Queue, or connection:queue} {--all : Undo queue:pause --all}";
    public override string Description => "Resume a paused queue";

    public override async Task<int> Handle()
    {
        if (!QueueControl.Shared) { Error(QueueControl.NotShared); return 1; }
        if (Flag("all") == Argument("queue") is not null) { Error("Name a queue, or pass --all."); return 1; }
        if (Flag("all"))
        {
            await QueueControl.ResumeAll();
            Info("Workers take jobs again. Queues that were paused by name stay paused.");
            return 0;
        }
        var (connection, queue) = QueueTargets.Parse(Argument("queue")!, config);
        await QueueControl.Resume(connection, queue);
        if (await QueueControl.AllPaused()) Line("All queues are still paused: run queue:continue --all.");
        else Info($"Queue [{connection}:{queue}] is running again.");
        return 0;
    }
}

internal sealed class QueueForgetCommand : Command
{
    public override string Signature => "queue:forget {id : Failed job id}";
    public override string Description => "Delete one failed job";

    public override async Task<int> Handle()
    {
        if (!long.TryParse(Argument("id"), out var id) || await QueueTargets.Manager.Failed().DeleteFailed(id) == 0)
        {
            Error($"No failed job with id \"{Argument("id")}\". Run queue:failed to see them.");
            return 1;
        }
        Info($"Failed job #{id} deleted.");
        return 0;
    }
}

internal sealed class QueueClearCommand : Command
{
    public override string Signature => "queue:clear {connection? : Queue connection (default: queue.default)} {--queue= : Queue (default: the connection's queue)}";
    public override string Description => "Delete every job from a queue, including delayed ones and jobs being worked on";

    public override async Task<int> Handle()
    {
        var manager = QueueTargets.Manager;
        var connection = Argument("connection") ?? manager.DefaultConnection;
        var queue = Option("queue") ?? manager.DefaultQueue(connection);
        var deleted = await manager.Workable(connection).Clear(queue);
        Info($"{deleted} job(s) deleted from [{connection}:{queue}].");
        return 0;
    }
}

internal sealed class QueueMonitorCommand(IConfiguration config) : Command
{
    public override string Signature => "queue:monitor {queues : Queues, or connection:queue pairs (comma separated)} {--max=1000 : Dispatch QueueBusy for a queue with at least this many jobs}";
    public override string Description => "Show the size of queues, and dispatch an event for long ones";

    public override async Task<int> Handle()
    {
        if (!long.TryParse(Option("max"), out var max)) { Error("--max is a number of jobs."); return 1; }
        foreach (var name in Argument("queues")!.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var (connection, queue) = QueueTargets.Parse(name, config);
            var size = await QueueTargets.Manager.Workable(connection).Size(queue);
            var paused = QueueControl.Shared && await QueueControl.IsPaused(connection, queue);
            Line($"  {$"[{connection}:{queue}]",-32} {size,8} {(size >= max ? "BUSY" : "OK")}{(paused ? " (paused)" : "")}");
            if (size >= max) await Event.Dispatch(new QueueBusy(connection, queue, size));
        }
        return 0;
    }
}
