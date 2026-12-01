using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Text.RegularExpressions;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.Panel;

public sealed class PanelOptions
{
    public string Title { get; set; } = "Control panel";
    public Func<HttpContext, Task<bool>> CanAccess { get; set; } = _ => Task.FromResult(false);
    internal List<Type> Resources { get; } = [];
    public void Resource<T>() where T : Resource => Resources.Add(typeof(T));
}

public static class PanelServices
{
    /// <summary>Opt into /admin. Access and resource operations deny by default, including in Development.</summary>
    public static IServiceCollection AddPanel(this IServiceCollection services, Action<PanelOptions> configure)
    {
        if (services.Any(s => s.ServiceType == typeof(PanelOptions)))
            throw new InvalidOperationException("Only one panel can be registered.");
        var options = new PanelOptions();
        configure(options);
        services.AddSingleton(options);
        foreach (var type in options.Resources.Distinct()) services.AddScoped(type);
        return services;
    }
}

public sealed class PanelProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config) =>
        services.AddMvcCore().AddApplicationPart(typeof(PanelProvider).Assembly);

    public override void Boot(WebApplication app)
    {
        if (app.Services.GetService<PanelOptions>() is not { } options) return;
        using (var scope = app.Services.CreateScope())
        {
            var slugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var type in options.Resources)
            {
                var resource = (Resource)scope.ServiceProvider.GetRequiredService(type);
                if (!Regex.IsMatch(resource.Slug, "^[a-z][a-z0-9-]*$") || resource.Slug == "assets" || !slugs.Add(resource.Slug))
                    throw new InvalidOperationException("Resource slugs must be unique lowercase URL segments; 'assets' is reserved.");
            }
        }
        Route.Prefix("/admin").Name("panel.").Middleware("auth").Group(() =>
        {
            Route.Get<PanelController>("", c => c.Index).Name("index");
            Route.Get<PanelController>("/assets/{asset}", c => c.Asset);
            Route.Get<PanelController>("/{resource}", c => c.List).Name("list");
            Route.Get<PanelController>("/{resource}/create", c => c.Create);
            Route.Post<PanelController>("/{resource}/create", c => c.Store);
            Route.Get<PanelController>("/{resource}/{id:long}/edit", c => c.Edit);
            Route.Post<PanelController>("/{resource}/{id:long}/edit", c => c.Update);
            Route.Get<PanelController>("/{resource}/{id:long}/delete", c => c.ConfirmDelete);
            Route.Post<PanelController>("/{resource}/{id:long}/delete", c => c.Delete);
        });
    }
}
