using SampleApp.Controllers;

namespace SampleApp.Routes;

/// <summary>Web routes, registered by app/Providers/RouteServiceProvider.</summary>
public static class Web
{
    public static void Map()
    {
        Route.Get<HomeController>("/", c => c.Index).Name("home");

        Route.Middleware("guest").Group(() =>
        {
            Route.Get<AuthController>("/login", c => c.ShowLogin).Name("login");
            Route.Post<AuthController>("/login", c => c.Login);
            Route.Get<AuthController>("/register", c => c.ShowRegister).Name("register");
            Route.Post<AuthController>("/register", c => c.Register);
        });

        Route.Middleware("auth").Group(() =>
        {
            Route.Post<AuthController>("/logout", c => c.Logout).Name("logout");
            Route.Resource<PostController>("/posts", parameter: "post");
        });
    }
}
