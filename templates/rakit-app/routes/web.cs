using RakitApp.Controllers;

namespace RakitApp.Routes;

/// <summary>Web routes, registered by app/Providers/RouteServiceProvider.</summary>
public static class Web
{
    public static void Map()
    {
        Route.Get<HomeController>("/", c => c.Index).Name("home");
    }
}
