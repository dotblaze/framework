using System.Reflection;
using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Widgets;
using Microsoft.AspNetCore.Http;

namespace DotBlaze.Panel;

public partial class PanelOptions
{
    public string Title { get; set; } = "Control panel";
    /// <summary>The panel's primary color (a CSS color such as "#6366f1"); null keeps the default amber.</summary>
    public string? PrimaryColorValue { get; internal set; }
    public Func<HttpContext, Task<bool>> CanAccess { get; set; } = _ => Task.FromResult(false);
    public string IdValue { get; internal set; } = "admin";
    public string PathValue { get; internal set; } = "admin";
    internal List<Type> ResourceTypes { get; } = [];
    internal List<Type> WidgetTypes { get; } = [];
    internal List<string> MiddlewareNames { get; } = [];
    internal Dictionary<string, PanelRoute> Routes { get; } = [];
    internal ITenantResolver? TenantResolver { get; set; }
    internal List<Contracts.IPlugin> Plugins { get; } = [];
    public bool HasTenancy => TenantResolver is not null;
    public string ContentRoot => Root + (HasTenancy && PanelContext.Current.TenantKey is { } key ? "/" + Uri.EscapeDataString(key) : "");
    public Contracts.IPlugin GetPlugin(string id) => Plugins.Single(p => p.GetId() == id);
    public void Resource<T>() where T : Resource => ResourceTypes.Add(typeof(T));
    public string Root => "/" + PathValue;
    public string ResourceUrl(Resource resource, string operation = "list", string? id = null)
    {
        var route = Routes.Values.FirstOrDefault(r => r.ResourceType == resource.GetType() && r.Operation == operation);
        if (route is null) return ContentRoot + "/" + resource.Slug;
        return ContentRoot + route.Path.Replace("{record}", Uri.EscapeDataString(id ?? ""));
    }
}

public sealed partial class Panel : PanelOptions
{
    public static Panel Make() => new();
    public Panel Id(string id) { IdValue = id; return this; }
    public Panel Path(string path) { PathValue = path.Trim('/'); return this; }
    public Panel BrandName(string name) { Title = name; return this; }
    /// <summary>Sets the primary color used for buttons, links and the active navigation item; shades derive from it.</summary>
    public Panel PrimaryColor(string color)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(color, @"^(#[0-9a-fA-F]{3,8}|(rgb|rgba|hsl|hsla|oklch|oklab)\([0-9a-zA-Z.,%/ \-]+\)|[a-zA-Z]+)$"))
            throw new ArgumentException("Use a CSS color such as #6366f1, rgb(99 102 241) or oklch(...).", nameof(color));
        PrimaryColorValue = color; ColorPalettes["primary"] = Support.Colors.Color.From(color); return this;
    }
    public Panel Access(Func<HttpContext, Task<bool>> access) { CanAccess = access; return this; }
    public Panel Resources(params Type[] resources) { ResourceTypes.AddRange(resources); return this; }
    public Panel DiscoverResources(Assembly assembly, string @namespace)
    {
        ResourceTypes.AddRange(assembly.GetTypes().Where(t => !t.IsAbstract && !t.ContainsGenericParameters && typeof(Resource).IsAssignableFrom(t) && !typeof(Resources.RelationManagers.IRelationManager).IsAssignableFrom(t)
            && (t.Namespace == @namespace || t.Namespace?.StartsWith(@namespace + ".", StringComparison.Ordinal) == true)));
        return this;
    }
    public Panel Widgets(params Type[] widgets) { WidgetTypes.AddRange(widgets); return this; }
    public Panel Middleware(params string[] middleware) { MiddlewareNames.AddRange(middleware); return this; }
    public Panel Tenant<T>(string ownershipRelationship = "Tenant", string? slugAttribute = null) where T : Model<T>, new()
    { TenantResolver = new TenantResolver<T>(ownershipRelationship, slugAttribute); return this; }
    public Panel Plugin(Contracts.IPlugin plugin)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(plugin.GetId());
        if (Plugins.Any(p => p.GetId() == plugin.GetId())) throw new InvalidOperationException("Plugin IDs must be unique within a panel.");
        Plugins.Add(plugin);
        plugin.Register(this);
        return this;
    }
}

internal sealed record PanelRoute(Type ResourceType, Type? PageType, string Operation, string Path);
