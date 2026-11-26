using SampleApp.Controllers;

namespace SampleApp.Routes;

/// <summary>Web routes, registered by app/Providers/RouteServiceProvider.</summary>
public static class Web
{
    public static void Map()
    {
        Route.Get<HomeController>("/", c => c.Index).Name("home");

        Route.Middleware("auth", "verified").Group(() =>
        {
            Route.Resource<PostController>("/posts", parameter: "post");

            Route.Get<NotificationController>("/notifications", c => c.Index).Name("notifications.index");
            Route.Post<NotificationController>("/notifications/read", c => c.MarkAllRead).Name("notifications.read");

            // Sensitive: the password is asked again (at most every 3 hours).
            Route.Get<AccountController>("/settings", c => c.Show).Name("settings").Middleware("password.confirm");
            Route.Delete<AccountController>("/settings/account", c => c.Destroy).Name("account.destroy").Middleware("password.confirm");
        });
    }
}
