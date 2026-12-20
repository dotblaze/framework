using SampleApp.Models;

namespace SampleApp.Providers;

public class AppServiceProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config)
    {
        services.AddTrustProxies(); // Configure KnownProxies / KnownIPNetworks for your reverse proxy.
        services.AddTrustHosts();   // Production requests must match the host in APP_URL.
    }

    public override void Boot(WebApplication app)
    {
        // Runs after all services are registered (event listeners, route middleware aliases, ...).
        Route.AliasMiddleware<Middleware.SetLocale>("locale");
        Route.PushMiddlewareToGroup("web", "locale");
        DotBlaze.Health.HealthChecks.Map(details: () => Gate.Allows("health.details")).Database().CacheStore();
        Route.View("/about-framework", "about", "DotBlaze");
    }
}
