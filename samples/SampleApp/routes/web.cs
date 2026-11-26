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
        });
    }
}
