using RakitApp.Routes;

namespace RakitApp.Providers;

public class RouteServiceProvider : Provider
{
    public override void Boot(WebApplication app)
    {
        Web.Map();
    }
}
