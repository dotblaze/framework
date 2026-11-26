namespace SampleApp.Providers;

public class AppServiceProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config)
    {
        // Register application services here.
    }

    public override void Boot(WebApplication app)
    {
        // Runs after all services are registered (event listeners, route middleware aliases, ...).
        Route.AliasMiddleware<Middleware.SetLocale>("locale");
        Route.PushMiddlewareToGroup("web", "locale");
    }
}
