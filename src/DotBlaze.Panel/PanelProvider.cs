using System.Text.RegularExpressions;
using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Widgets;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.Panel;

public abstract class PanelProvider : Provider
{
    public abstract Panel Panel(Panel panel);
    public override void Register(IServiceCollection services, IConfiguration config) => services.AddPanel(Panel(global::DotBlaze.Panel.Panel.Make()));
}

public static class PanelServices
{
    public static IServiceCollection AddPanel(this IServiceCollection services, Action<PanelOptions> configure)
    {
        var options = new PanelOptions(); configure(options); return Register(services, options);
    }
    public static IServiceCollection AddPanel(this IServiceCollection services, Panel panel) => Register(services, panel);
    static IServiceCollection Register(IServiceCollection services, PanelOptions options)
    {
        if (!Regex.IsMatch(options.IdValue, "^[a-z][a-z0-9-]*$") || !Regex.IsMatch(options.PathValue, "^[a-z][a-z0-9-]*(/[a-z][a-z0-9-]*)*$"))
            throw new InvalidOperationException("Panel IDs and paths must use lowercase URL segments.");
        foreach (var existing in services.Where(s => s.ServiceType == typeof(PanelOptions)).Select(s => (PanelOptions)s.ImplementationInstance!))
            if (existing.IdValue == options.IdValue || existing.PathValue == options.PathValue || existing.PathValue.StartsWith(options.PathValue + "/") || options.PathValue.StartsWith(existing.PathValue + "/"))
                throw new InvalidOperationException("Panel IDs and non-overlapping paths must be unique.");
        if (options.HasMultiFactorAuthentication && (!options.HasLogin || !options.HasProfile))
            throw new InvalidOperationException("Panel MFA requires Login() and Profile().");
        services.AddSingleton(options);
        foreach (var type in options.ResourceTypes.Distinct())
        {
            if (type.IsAbstract || type.ContainsGenericParameters || !typeof(Resource).IsAssignableFrom(type)) throw new InvalidOperationException("Register concrete resource types.");
            services.TryAddScoped(type);
        }
        foreach (var type in options.WidgetTypes.Distinct())
        {
            if (type.IsAbstract || !typeof(Widget).IsAssignableFrom(type)) throw new InvalidOperationException("Register concrete widget types.");
            services.TryAddScoped(type);
        }
        services.TryAddScoped<PanelRuntime>();
        services.TryAddScoped<PanelContext>();
        return services;
    }
}

public sealed class PanelPackageProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config) =>
        services.AddMvcCore().AddApplicationPart(typeof(PanelPackageProvider).Assembly);

    public override void Boot(WebApplication app)
    {
        Route.Get<Components.ComponentAssetsController>("/_components/{asset}", c => c.Show);
        using var scope = app.Services.CreateScope();
        Route.AliasMiddleware<AuthenticatePanel>("panel-auth");
        Route.AliasMiddleware<RequirePanelMfa>("panel-mfa");
        Route.AliasMiddleware<VerifiedPanelEmail>("panel-verified");
        foreach (var options in app.Services.GetServices<PanelOptions>())
        {
            var slugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            options.Routes.Clear();
            var auth = "auth";
            if (options.HasLogin)
            {
                auth = "panel-auth:" + options.IdValue;
                slugs.UnionWith([options.LoginSlug, "logout"]);
                Route.Prefix(options.Root).Name("panel." + options.IdValue + ".").Group(() =>
                {
                    Route.Get<PanelLoginController>("/" + options.LoginSlug, c => c.Show).Name("auth.login");
                    Route.Post<PanelLoginController>("/" + options.LoginSlug, c => c.SubmitCredentials).Name("auth.submit");
                });
            }
            if (options.HasAccountPages)
                PanelAccountRoutes.Map(options, auth, slugs);
            var protectedMiddleware = new List<string> { auth };
            if (options.RequiresEmailVerification) protectedMiddleware.Add("panel-verified:" + options.IdValue);
            if (options.HasMultiFactorAuthentication) protectedMiddleware.Add("panel-mfa:" + options.IdValue);
            protectedMiddleware.AddRange(options.MiddlewareNames);
            Route.Prefix(options.Root).Name("panel." + options.IdValue + ".").Middleware(protectedMiddleware.ToArray()).Group(() =>
            {
                Route.Get<PanelController>("", c => c.Index).Name("index");
                if (!options.HasAccountPages) Route.Get<PanelController>("/assets/{asset}", c => c.Asset).Name("asset");
                if (options.HasTenancy) Route.Get<PanelController>("/{tenant}", c => c.Index).Name("tenant-index");
                var tenantPrefix = options.HasTenancy ? "/{tenant}" : "";
                if (options.HasGlobalSearch)
                    Route.Get<PanelController>(tenantPrefix + "/_search", c => c.GlobalSearch).Name("global-search");
                foreach (var type in options.ResourceTypes.Distinct())
                {
                    var resource = (Resource)scope.ServiceProvider.GetRequiredService(type);
                    if (!Regex.IsMatch(resource.Slug, "^[a-z][a-z0-9-]*$") || resource.Slug == "assets" || !slugs.Add(resource.Slug))
                        throw new InvalidOperationException("Resource slugs must be unique lowercase URL segments; 'assets' is reserved.");
                    var patterns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var (key, registration) in resource.GetPages())
                    {
                        if (!Regex.IsMatch(key, "^[a-z][a-z0-9-]*$") || !Regex.IsMatch(registration.Path, "^/(?:[a-z][a-z0-9-]*|\\{record\\})?(?:/(?:[a-z][a-z0-9-]*|\\{record\\}))*$"))
                            throw new InvalidOperationException("Use safe page names and paths containing only literals and {record}.");
                        var page = (Page)ActivatorUtilities.CreateInstance(scope.ServiceProvider, registration.PageType);
                        if (page.Operation is not ("list" or "create" or "edit" or "view" or "relation")) throw new InvalidOperationException("Unsupported resource page operation.");
                        if (!page.ResourceType.IsAssignableFrom(type)) throw new InvalidOperationException("A page must belong to its resource.");
                        if ((page.Operation is "edit" or "view" or "relation") != registration.Path.Contains("{record}")) throw new InvalidOperationException("Record pages require {record}; list/create pages cannot contain it.");
                        var path = options.ResourcePath(resource) + registration.Path.TrimEnd('/');
                        if (!patterns.Add(path)) throw new InvalidOperationException("Page paths must be unique.");
                        var name = resource.Slug + "." + key;
                        options.Routes.Add(name, new(type, registration.PageType, page.Operation, path));
                        Route.Get<PanelController>(tenantPrefix + path, c => c.Show).Name(name);
                        if (page.Operation is "create" or "edit") Route.Post<PanelController>(tenantPrefix + path, c => c.Submit).Name(name + ".save");
                    }
                    var delete = options.ResourcePath(resource) + "/{record}/delete";
                    if (!patterns.Add(delete)) throw new InvalidOperationException("The delete path is reserved.");
                    options.Routes.Add(resource.Slug + ".delete", new(type, null, "delete", delete));
                    Route.Get<PanelController>(tenantPrefix + delete, c => c.Show).Name(resource.Slug + ".delete");
                    Route.Post<PanelController>(tenantPrefix + delete, c => c.Submit).Name(resource.Slug + ".delete.save");
                }
                options.PageRoutes.Clear();
                var pagePatterns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var customPages = options.PageTypes.Distinct().Where(t => !typeof(Pages.Dashboard).IsAssignableFrom(t))
                    .Select(t => (Pages.Page)ActivatorUtilities.CreateInstance(scope.ServiceProvider, t));
                // Conventional routes match in registration order: literals must precede parameters.
                foreach (var custom in customPages.OrderBy(p => Regex.Replace(p.Slug, "\\{[^}]+\\}", "~"), StringComparer.Ordinal))
                {
                    var slug = custom.Slug;
                    var root = slug.Split('/')[0];
                    var parameters = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                        { "controller", "action", "area", "dotblaze_controller", "tenant" };
                    if (!Regex.IsMatch(slug, "\\A[a-z][a-z0-9-]*(?:/(?:[a-z][a-z0-9-]*|\\{[a-zA-Z][a-zA-Z0-9_]*\\}))*(?:/\\{[a-zA-Z][a-zA-Z0-9_]*\\?\\})?\\z") ||
                        root == "assets" || slugs.Contains(root) ||
                        Regex.Matches(slug, "\\{([^}]+)\\}").Any(m => !parameters.Add(m.Groups[1].Value.TrimEnd('?'))) ||
                        !pagePatterns.Add(Regex.Replace(slug, "\\{[^}]+\\}", "{}")))
                        throw new InvalidOperationException($"Page slug '{slug}' is taken or invalid. Use lowercase literal segments and unique {{parameter}} segments after a literal prefix, with at most one optional {{parameter?}} at the end; panel routes and routing parameter names are reserved.");
                    options.PageRoutes.Add("page-" + slug, custom.GetType());
                    Route.Get<PanelController>(tenantPrefix + "/" + slug, c => c.Page).Name("page-" + slug);
                }
                Route.Get<PanelController>("/{resource}", c => c.Unknown).Name("unknown");
            });
        }
    }
}
