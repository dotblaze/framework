using SampleApp.Controllers;

namespace SampleApp.Routes;

/// <summary>Login, registration, and logout routes, registered by app/Providers/RouteServiceProvider.</summary>
public static class AuthRoutes
{
    public static void Map()
    {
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
        });
    }
}
