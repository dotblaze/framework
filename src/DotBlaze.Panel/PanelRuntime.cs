using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Widgets;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Panel;

/// <summary>
/// What a schema renders against: its components, the form state (Values/Errors, bound under StatePath when live),
/// and for infolists the Record being displayed. Operation is create, edit, view or action.
/// </summary>
public sealed record SchemaView(IReadOnlyList<Schemas.Component> Components, IReadOnlyDictionary<string, string> Values,
    IReadOnlyDictionary<string, string> Errors, string? StatePath = null)
{
    public string? IdPrefix { get; init; }
    public object? Record { get; init; }
    public string Operation { get; init; } = "edit";
    /// <summary>Columns of the grid the components are placed in.</summary>
    public int Columns { get; init; } = 1;
    public static SchemaView ForRecord(IReadOnlyList<Schemas.Component> components, object record, int columns = 1) =>
        new(components, new Dictionary<string, string>(), new Dictionary<string, string>()) { Record = record, Operation = "view", Columns = columns };
}

/// <summary>The model of a component view: the component and the schema it renders in.</summary>
public sealed record ComponentView(Schemas.Component Component, SchemaView Schema)
{
    public string Id => (Schema.IdPrefix is { } prefix ? prefix + "-" : "") + (Schema.StatePath ?? "form") + "-" + Component.Name;
    public string? StatePath => Schema.StatePath is null ? null : Schema.StatePath + "." + Component.Name;
    public string Value => Schema.Values.GetValueOrDefault(Component.Name, (Component as Forms.Components.Field)?.DefaultValue ?? "");
    public string? Error => Schema.Errors.GetValueOrDefault(Component.Name);
    /// <summary>Renders the child components (of a layout component) in a grid with the given column count.</summary>
    public SchemaView Children(IReadOnlyList<Schemas.Component> children, int columns = 1) => Schema with { Components = children, Columns = columns };
}

/// <summary>The model of a table cell view.</summary>
public sealed record CellView(Tables.Columns.Column Column, object Record, string RecordId, bool Live, string? ResourceSlug = null)
{
    public object? State => Column.State(Record);
    public string Display => Column.Display(Record);
}

/// <summary>The model of a table filter view: the filter and the current filter state (bound under FilterValues when live).</summary>
public sealed record FilterView(Tables.Filters.BaseFilter Filter, IReadOnlyDictionary<string, string> State, bool Live)
{
    public string StatePath { get; init; } = "FilterValues";
    public string ListPath { get; init; } = "FilterLists";
    public string RulesPath { get; init; } = "QueryBuilderData";
    public string? IdPrefix { get; init; }
    public string? TableName { get; init; }
    public IReadOnlyList<Dictionary<string, string>>? Rules { get; init; }
}

public sealed partial class PanelView
{
    public required PanelOptions Options { get; init; }
    public string Title => Options.Title;
    public required IReadOnlyList<Resource> Navigation { get; init; }
    public Resource? Resource { get; init; }
    public ResourcePage? Page { get; init; }
    public ResourceForm? Form { get; set; }
    public IReadOnlyList<ResourceEntry> Entries { get; init; } = [];
    /// <summary>The record on a view page.</summary>
    public object? Record { get; init; }
    public IReadOnlyList<Stat> Stats => Widgets.OfType<StatsOverviewWidget>().SelectMany(w => w.Stats).ToArray();
    /// <summary>Loaded, authorized widgets of the dashboard (or page), in order.</summary>
    public IReadOnlyList<Widget> Widgets { get; init; } = [];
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

public sealed partial class PanelRuntime(IEnumerable<PanelOptions> panels, IServiceProvider services, IHttpContextAccessor accessor)
{
    public async Task Initialize(string panelId, string? tenantKey = null)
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
    /// <summary>Resolves, authorizes and loads widgets, ordered by Sort.</summary>
    internal async Task<IReadOnlyList<Widget>> LoadWidgets(IEnumerable<Type> types)
    {
        var widgets = new List<Widget>();
        foreach (var type in types.Distinct())
        {
            var widget = (Widget)(services.GetService(type) ?? ActivatorUtilities.CreateInstance(services, type));
            if (!await widget.CanView()) continue;
            await widget.Load();
            widgets.Add(widget);
        }
        return widgets.OrderBy(w => w.Sort).ToArray();
    }
    internal PanelOptions Options(string id) => panels.SingleOrDefault(p => p.IdValue == id) ?? throw new AuthorizationException();
    internal async Task<Resource> Relation(string panelId, string pageKey, string ownerId, string relation, bool write = false)
    {
        var (options, resource, route, page) = await Resolve(panelId, pageKey);
        if (route.Operation is not ("edit" or "view" or "relation")) throw new AuthorizationException();
        var type = route.Operation == "relation" ? page?.RelationManagerType
            : resource.GetRelationManagers().GetValueOrDefault(relation);
        if (type is null || type.IsAbstract || !typeof(Resources.RelationManagers.IRelationManager).IsAssignableFrom(type) || !typeof(Resource).IsAssignableFrom(type)) throw new AuthorizationException();
        var manager = (Resource)ActivatorUtilities.CreateInstance(services, type);
        var definition = (Resources.RelationManagers.IRelationManager)manager;
        var owner = definition.RelatedResource is not null ? await resource.FindParentRecord(ownerId)
            : await resource.Owner(ownerId, write || route.Operation == "edit");
        definition.SetOwner(owner);
        var related = await RelatedResource(options, resource, owner, manager);
        definition.SetRelatedResource(related == manager ? null : related);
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
            if (resource.GetParentResourceRegistration() is null && await resource.CanView()) resources.Add(resource);
        }
        return resources.OrderBy(r => r.NavigationSort).ThenBy(r => r.Label).ToArray();
    }
    internal async Task<(PanelOptions Options, Resource Resource, PanelRoute Route, Page? Page)> Resolve(string panelId, string pageKey)
    {
        var options = Options(panelId);
        await Navigation(options);
        if (!options.Routes.TryGetValue(pageKey, out var route)) throw new AuthorizationException();
        var resource = options.ResourceDefinition(route.ResourceType);
        await ScopeParents(options, resource);
        if (!await resource.CanView()) throw new AuthorizationException();
        var page = route.PageType is null ? null : (Page)ActivatorUtilities.CreateInstance(services, route.PageType);
        return (options, resource, route, page);
    }
    /// <summary>Where the panel offers deleting a record: the table's record actions and the header actions of its edit and view pages.</summary>
    internal IReadOnlyList<Actions.Action> DeleteActions(PanelOptions options, Resource resource) =>
    [
        .. resource.RecordActionDefinitions,
        .. options.Routes.Values.Where(r => r.ResourceType == resource.GetType() && r.Operation is "edit" or "view" && r.PageType is not null)
            .SelectMany(r => ((Page)ActivatorUtilities.CreateInstance(services, r.PageType!)).GetHeaderActions())
    ];
    internal async Task<PanelView> Build(string panelId, string pageKey = "", string? id = null,
        string search = "", string sort = "", bool descending = false, int page = 1, IReadOnlyDictionary<string, string>? filters = null)
    {
        var options = Options(panelId);
        var navigation = await Navigation(options);
        if (pageKey.Length == 0)
        {
            var dashboard = await BuildPage(panelId, null);
            var tenants = new Dictionary<string, string>();
            if (options.TenantResolver is { } resolver && Auth.User<IAuthenticatable>() is Contracts.IHasTenants user)
                foreach (var tenant in await user.GetTenants(options))
                    if (resolver.ModelType.IsInstanceOfType(tenant) && await user.CanAccessTenant(tenant))
                        tenants[resolver.Key(tenant)] = tenant.GetType().GetProperty("Name")?.GetValue(tenant)?.ToString() ?? resolver.Key(tenant);
            var view = new PanelView { Options = options, Navigation = navigation, Widgets = dashboard.Widgets, Tenants = tenants, CustomPage = dashboard.CustomPage };
            view.PageModel = new() { Page = dashboard.CustomPage!, Panel = view, Widgets = dashboard.Widgets, HeaderWidgets = dashboard.PageModel!.HeaderWidgets, FooterWidgets = dashboard.PageModel.FooterWidgets };
            return view;
        }
        var (_, resource, route, pageDefinition) = await Resolve(panelId, pageKey);
        search ??= "";
        sort ??= "";
        filters ??= new Dictionary<string, string>();
        if (page < 1 || page > 1000000 || search.Length > 200 || sort.Length > 200 ||
            sort.Length > 0 && !resource.Columns.Any(c => c.Name == sort && c.IsSortable)) throw new ArgumentException("Invalid table parameters.");
        if (filters.Any(f => !resource.Filters.Any(d => d.StateKeys.Contains(f.Key))) || resource.Filters.Any(d => d.Validate(filters) is not null)) throw new ArgumentException("Invalid filter.");
        var mode = route.Operation;
        if (mode is "edit" or "view" or "delete" or "relation" && string.IsNullOrEmpty(id)) throw new ArgumentException("A record is required.");
        if (mode == "create" && !await resource.CanCreate()) throw new AuthorizationException();
        if (mode == "relation") await Relation(panelId, pageKey, id!, pageDefinition!.RelationManagerType!.Name);
        var headerActions = new List<Actions.Action>();
        foreach (var action in pageDefinition?.GetHeaderActions() ?? [])
        {
            if (action.Kind == "delete" && id is not null)
            {
                try { await resource.ConfirmDelete(id, [action]); }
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
            Form = mode switch { "create" => await resource.NewForm(), "edit" => await resource.Edit(id!), "delete" => await resource.ConfirmDelete(id!, DeleteActions(options, resource)), _ => null },
            Entries = mode == "view" ? await resource.ViewRecord(id!) : [],
            Record = mode == "view" ? await resource.ViewedRecord(id!) : null,
            HeaderActions = headerActions
        };
    }
}
