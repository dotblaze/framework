namespace DotBlazeApp.Routes;

/// <summary>
/// Scheduled tasks, registered by app/Providers/RouteServiceProvider. Run them with `dotblaze schedule:work`, or a cron
/// entry that calls `dotblaze schedule:run` every minute; `dotblaze schedule:list` shows when each runs next.
/// </summary>
public static class ConsoleRoutes
{
    public static void Map()
    {
        Schedule.Command("queue:prune-batches --hours=48").Daily();

        // Schedule.Command("emails:send").DailyAt("13:00");
        // Schedule.Job(new PruneOldReports()).Weekly().OnOneServer();
    }
}
