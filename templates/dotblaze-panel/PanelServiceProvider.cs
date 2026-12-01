using DotBlaze;
using DotBlaze.Panel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace PanelApp.Providers;

public sealed class PanelServiceProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config)
    {
        services.AddPanel(panel =>
        {
            panel.Title = "Control panel";
            // Deny until you explicitly choose which authenticated users can enter.
            panel.CanAccess = _ => Task.FromResult(false);
            // Register your own resources here: panel.Resource<ProductResource>();
        });
    }
}
