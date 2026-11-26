using SampleApp.Controllers;

namespace SampleApp.Routes;

/// <summary>Web routes, registered by app/Providers/RouteServiceProvider.</summary>
public static class Web
{
    public static void Map()
    {
        Route.Get<HomeController>("/", c => c.Index).Name("home");

        Route.Middleware("auth").Group(() =>
        {
            Route.Resource<PostController>("/posts", parameter: "post");
        });
    }
}
