using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Widgets;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Panel;

public sealed record SchemaView(IReadOnlyList<Schemas.Component> Components, IReadOnlyDictionary<string, string> Values,
    IReadOnlyDictionary<string, string> Errors, string? StatePath = null);

public sealed class PanelView
{
    public required PanelOptions Options { get; init; }
    public string Title => Options.Title;
    public required IReadOnlyList<Resource> Navigation { get; init; }
    public Resource? Resource { get; init; }
    public ResourcePage? Page { get; init; }
    public ResourceForm? Form { get; set; }
    public IReadOnlyList<ResourceEntry> Entries { get; init; } = [];
    public IReadOnlyList<Stat> Stats { get; init; } = [];
    public IReadOnlyList<Actions.Action> HeaderActions { get; init; } = [];
    public string Mode { get; init; } = "index";
    public string PageKey { get; init; } = "";
    public string? RecordId { get; init; }
    public string Search { get; init; } = "";
    public string Sort { get; init; } = "";
    public bool Descending { get; init; }
    public IReadOnlyDictionary<string, string> FilterValues { get; init; } = new Dictionary<string, string>();
    public bool CanCreate { get; init; }
    public Live.ResourcePageComponent? LiveComponent { get; set; }
    public IReadOnlyDictionary<string, string> Tenants { get; init; } = new Dictionary<string, string>();
}

public sealed class PanelRuntime(IEnumerable<PanelOptions> panels, IServiceProvider services, IHttpContextAccessor accessor)
{
    internal async Task Initialize(string panelId, string? tenantKey = null)
    {
        var options = Options(panelId);
        if (Auth.Id() is null || !await options.CanAccess(accessor.HttpContext!)) throw new AuthorizationException();
        var context = services.GetRequiredService<PanelContext>();
        tenantKey ??= accessor.HttpContext?.Request.RouteValues["tenant"]?.ToString();
        if (context.Panel == options && context.TenantKey == tenantKey && context.Booted.Contains(options.IdValue)) return;
        context.Panel = options; context.Tenant = null; context.TenantKey = tenantKey;
        if (options.TenantResolver is { } resolver && tenantKey is not null)
        {
            var tenant = await resolver.Find(tenantKey);
            if (Auth.User<IAuthenticatable>() is not Contracts.IHasTenants user || !await user.CanAccessTenant(tenant)) throw new AuthorizationException();
            context.Tenant = tenant;
        }
        if (context.Booted.Add(options.IdValue))
            foreach (var plugin in options.Plugins) await plugin.Boot(context);
    }
    internal PanelOptions Options(string id) => panels.SingleOrDefault(p => p.IdValue == id) ?? throw new AuthorizationException();
    internal async Task<Resource> Relation(string panelId, string pageKey, string ownerId, string relation, bool write = false)
    {
        var (_, resource, route, _) = await Resolve(panelId, pageKey);
        if (route.Operation is not ("edit" or "view")) throw new AuthorizationException();
        var owner = await resource.Owner(ownerId, write || route.Operation == "edit");
        var type = resource.GetRelations().SingleOrDefault(t => t.Name == relation) ?? throw new AuthorizationException();
        if (type.IsAbstract || !typeof(Resources.RelationManagers.IRelationManager).IsAssignableFrom(type) || !typeof(Resource).IsAssignableFrom(type)) throw new InvalidOperationException("Register concrete relation managers.");
        var manager = (Resource)ActivatorUtilities.CreateInstance(services, type);
        ((Resources.RelationManagers.IRelationManager)manager).SetOwner(owner);
        if (!await manager.CanView()) throw new AuthorizationException();
        return manager;
    }
    internal async Task<IReadOnlyList<Resource>> Navigation(PanelOptions options)
    {
        await Initialize(options.IdValue, PanelContext.Current.Panel == options ? PanelContext.Current.TenantKey : null);
        if (options.HasTenancy && PanelContext.Current.Tenant is null) return [];
        var resources = new List<Resource>();
        foreach (var type in options.ResourceTypes.Distinct())
        {
            var resource = (Resource)services.GetRequiredService(type);
            if (await resource.CanView()) resources.Add(resource);
        }
        return resources.OrderBy(r => r.NavigationSort).ThenBy(r => r.Label).ToArray();
    }
    internal async Task<(PanelOptions Options, Resource Resource, PanelRoute Route, Page? Page)> Resolve(string panelId, string pageKey)
    {
        var options = Options(panelId);
        var navigation = await Navigation(options);
        if (!options.Routes.TryGetValue(pageKey, out var route)) throw new AuthorizationException();
        var resource = navigation.SingleOrDefault(r => r.GetType() == route.ResourceType) ?? throw new AuthorizationException();
        var page = route.PageType is null ? null : (Page)ActivatorUtilities.CreateInstance(services, route.PageType);
        return (options, resource, route, page);
    }
    internal async Task<PanelView> Build(string panelId, string pageKey = "", string? id = null,
        string search = "", string sort = "", bool descending = false, int page = 1, IReadOnlyDictionary<string, string>? filters = null)
    {
        var options = Options(panelId);
        var navigation = await Navigation(options);
        if (pageKey.Length == 0)
        {
            var stats = new List<Stat>();
            foreach (var widgetType in options.HasTenancy && PanelContext.Current.Tenant is null ? [] : options.WidgetTypes)
            {
                var widget = (StatsOverviewWidget)services.GetRequiredService(widgetType);
                if (await widget.CanView()) stats.AddRange(await widget.GetStats());
            }
            var tenants = new Dictionary<string, string>();
            if (options.TenantResolver is { } resolver && Auth.User<IAuthenticatable>() is Contracts.IHasTenants user)
                foreach (var tenant in await user.GetTenants(options))
                    if (resolver.ModelType.IsInstanceOfType(tenant) && await user.CanAccessTenant(tenant))
                        tenants[resolver.Key(tenant)] = tenant.GetType().GetProperty("Name")?.GetValue(tenant)?.ToString() ?? resolver.Key(tenant);
            return new() { Options = options, Navigation = navigation, Stats = stats, Tenants = tenants };
        }
        var (_, resource, route, pageDefinition) = await Resolve(panelId, pageKey);
        search ??= "";
        sort ??= "";
        filters ??= new Dictionary<string, string>();
        if (page < 1 || page > 1000000 || search.Length > 200 || sort.Length > 200 ||
            sort.Length > 0 && !resource.Columns.Any(c => c.Name == sort && c.IsSortable)) throw new ArgumentException("Invalid table parameters.");
        if (filters.Any(f => !resource.Filters.Any(d => d.Name == f.Key && (f.Value.Length == 0 || d.Choices.ContainsKey(f.Value))))) throw new ArgumentException("Invalid filter.");
        var mode = route.Operation;
        if (mode is "edit" or "view" or "delete" && string.IsNullOrEmpty(id)) throw new ArgumentException("A record is required.");
        if (mode == "create" && !await resource.CanCreate()) throw new AuthorizationException();
        var headerActions = new List<Actions.Action>();
        foreach (var action in pageDefinition?.GetHeaderActions() ?? [])
        {
            if (action.Kind == "delete" && id is not null)
            {
                try { await resource.ConfirmDelete(id); }
                catch (AuthorizationException) { continue; }
            }
            headerActions.Add(action);
        }
        return new()
        {
            Options = options, Navigation = navigation, Resource = resource, PageKey = pageKey, RecordId = id, Mode = mode,
            Search = search, Sort = sort, Descending = descending, FilterValues = filters,
            CanCreate = mode == "list" && options.Routes.Values.Any(r => r.ResourceType == resource.GetType() && r.Operation == "create") && await resource.CanCreate(),
            Page = mode == "list" ? await resource.List(search.Trim(), sort, descending, page, filters) : null,
            Form = mode switch { "create" => await resource.NewForm(), "edit" => await resource.Edit(id!), "delete" => await resource.ConfirmDelete(id!), _ => null },
            Entries = mode == "view" ? await resource.ViewRecord(id!) : [],
            HeaderActions = headerActions
        };
    }
}
