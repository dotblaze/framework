using DotBlaze.Panel;
using SampleApp.Models;
using SampleApp.Panel;

namespace SampleApp.Providers;

public class AppServiceProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config)
    {
        services.AddPanel(panel =>
        {
            panel.Title = "Sample workspace";
            panel.CanAccess = _ => Task.FromResult(Auth.User<User>()?.EmailVerifiedAt is not null);
            panel.Resource<PostResource>();
        });
        services.AddTrustProxies(); // Configure KnownProxies / KnownIPNetworks for your reverse proxy.
        services.AddTrustHosts();   // Production requests must match the host in APP_URL.
    }

    public override void Boot(WebApplication app)
    {
        // Runs after all services are registered (event listeners, route middleware aliases, ...).
        Route.AliasMiddleware<Middleware.SetLocale>("locale");
        Route.PushMiddlewareToGroup("web", "locale");
    }
}
