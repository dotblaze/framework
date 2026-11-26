namespace SampleApp.Routes;

/// <summary>
/// Scheduled tasks, registered by app/Providers/RouteServiceProvider. Run them with `dotnet run -- schedule:work`, or a
/// cron entry that calls `dotnet run -- schedule:run` every minute; `schedule:list` shows when each runs next.
/// </summary>
public static class ConsoleRoutes
{
    public static void Map()
    {
        // Old job batches and expired cache entries do not need to stay around.
        Schedule.Command("queue:prune-batches --hours=48").Daily();

        // The home page caches its post statistics; refresh them every hour.
        Schedule.Call(() => Cache.Forget("post-stats")).Hourly().Name("refresh-post-stats");
    }
}
