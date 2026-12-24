namespace DotBlaze;

/// <summary>
/// Dispatched by <c>queue:monitor</c> for every queue with at least <c>--max</c> jobs. Listen to it to send an alert.
/// </summary>
public sealed record QueueBusy(string Connection, string Queue, long Size);

/// <summary>
/// The restart and pause signals between commands and running workers. They live in the default cache store, which every
/// server shares when it is redis or database.
/// </summary>
internal static class QueueControl
{
    const string RestartKey = "queue:restart", PausedAllKey = "queue:paused-all";
    static string PausedKey(string connection, string queue) => $"queue:paused:{connection}:{queue}";

    // A random value, not a time: clocks of servers differ.
    public static Task Restart() => Cache.Forever(RestartKey, Guid.NewGuid().ToString("N"));
    public static Task<string?> RestartId() => Cache.Get<string>(RestartKey);

    public static Task Pause(string connection, string queue, TimeSpan? duration) => Cache.Put(PausedKey(connection, queue), true, duration);
    public static Task PauseAll(TimeSpan? duration) => Cache.Put(PausedAllKey, true, duration);
    public static Task Resume(string connection, string queue) => Cache.Forget(PausedKey(connection, queue));
    public static Task ResumeAll() => Cache.Forget(PausedAllKey);
    public static Task<bool> AllPaused() => Cache.Has(PausedAllKey);
    public static async Task<bool> IsPaused(string connection, string queue) => await AllPaused() || await Cache.Has(PausedKey(connection, queue));

    /// <summary>False when the default cache store is this process's memory, so other processes never see a signal.</summary>
    public static bool Shared => Cache.Store().Raw is not MemoryCacheStore;

    public const string NotShared = "The default cache store is \"memory\", which other processes cannot see. Set cache.default to a database or redis store.";
}

/// <summary>What a worker knows about the signals. It asks the cache at most once per second, however fast its jobs are.</summary>
internal sealed class WorkerSignals(IServiceProvider root, ILogger log, string connection, string[] queues)
{
    static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    long? checkedAt;
    bool started, failing;
    string? initial;
    HashSet<string> paused = [];

    public bool Restart { get; private set; }
    public bool Paused(string queue) => paused.Contains(queue);

    public async Task Check()
    {
        if (checkedAt is { } at && System.Diagnostics.Stopwatch.GetElapsedTime(at) < Interval) return;
        checkedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            await ServiceScope.Run(root, async () =>
            {
                var id = await QueueControl.RestartId();
                if (!started) (started, initial) = (true, id);
                // A missing value is a cleared cache, not a restart.
                else if (id is not null && id != initial) Restart = true;

                var now = new HashSet<string>();
                var all = await QueueControl.AllPaused();
                foreach (var queue in queues) if (all || await QueueControl.IsPaused(connection, queue)) now.Add(queue);
                paused = now;
            });
            failing = false;
        }
        catch (Exception e)
        {
            // Jobs matter more than signals: keep working with what was known last.
            if (!failing) log.LogWarning(e, "The queue worker cannot read restart and pause signals from the cache");
            failing = true;
        }
    }
}
