using DotBlazeApp.Routes;

namespace DotBlazeApp.Providers;

public class RouteServiceProvider : Provider
{
    public override void Boot(WebApplication app)
    {
        Web.Map();
        Api.Map();
        ConsoleRoutes.Map();
        Channels.Map();
    }
}
