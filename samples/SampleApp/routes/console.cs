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

        if (Uri.TryCreate(Config.Get<string>("operations.geocoder_url"), UriKind.Absolute, out var endpoint) &&
            endpoint.Scheme == Uri.UriSchemeHttps)
            Artisan.Command("editorial:locate {address}", async (ClosureCommand command, string address) =>
            {
                using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
                    { Timeout = TimeSpan.FromSeconds(10) };
                var point = await new DotBlaze.Geography.HttpGeocoder(http, endpoint).Locate(address);
                command.Info(point is { } value ? FormattableString.Invariant($"{value.Latitude}, {value.Longitude}") : "No match.");
            }).Purpose("Look up a public place with the configured geocoder");

        if (Config.Get<string>("operations.daily_team") is { Length: > 0 } team &&
            Config.Get<string>("operations.daily_user") is { Length: > 0 } member)
            Schedule.Call(() => DotBlaze.Panel.Operations.ReportJob.ScheduleSaved("editorial", team, member))
                .Daily().Name("editorial-saved-report");

        if (long.TryParse(Config.Get<string>("operations.billing_team"), out var billingTeam) &&
            long.TryParse(Config.Get<string>("operations.monthly_idr"), out var price) &&
            DateOnly.TryParseExact(Config.Get<string>("operations.billing_start"), "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var start))
            Schedule.Call(() => new Editorial.MonthlyLedger(billingTeam, start, price).PostThrough(DateOnly.FromDateTime(DateTime.UtcNow)))
                .Daily().Name("editorial-ledger");

        // Old job batches and expired cache entries do not need to stay around.
        Schedule.Command("queue:prune-batches --hours=48").Daily();

        // The home page caches its post statistics; refresh them every hour.
        Schedule.Call(() => Cache.Forget("post-stats")).Hourly().Name("refresh-post-stats");
    }
}
