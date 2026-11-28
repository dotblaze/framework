using SampleApp.Models;

namespace SampleApp.Routes;

/// <summary>
/// Closure commands and scheduled tasks, registered by app/Providers/RouteServiceProvider. Run them with `dotnet run -- schedule:work`, or a
/// cron entry that calls `dotnet run -- schedule:run` every minute; `schedule:list` shows when each runs next.
/// </summary>
public static class ConsoleRoutes
{
    public static void Map()
    {
        Artisan.Command("inspire", (ClosureCommand command) => command.Comment(Inspiring.Quote()))
            .Purpose("Display an inspiring quote");

        // Arguments and options fill closure parameters by name; services come from dependency injection.
        Artisan.Command("posts:count {--user= : Only this user's posts}", async (ClosureCommand command, long? user) =>
        {
            var query = Post.Query();
            if (user is { } id) query = query.Where(p => p.UserId == id);
            command.Info($"{await query.Count()} posts");
        }).Purpose("Count the posts");

        // Old job batches and expired cache entries do not need to stay around.
        Schedule.Command("queue:prune-batches --hours=48").Daily();

        // The home page caches its post statistics; refresh them every hour.
        Schedule.Call(() => Cache.Forget("post-stats")).Hourly().Name("refresh-post-stats");
    }
}
