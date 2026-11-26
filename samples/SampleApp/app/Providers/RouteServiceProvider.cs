using SampleApp.Routes;

namespace SampleApp.Providers;

public class RouteServiceProvider : Provider
{
    public override void Boot(WebApplication app)
    {
        Web.Map();
        Api.Map();
        AuthRoutes.Map();
    }
}
