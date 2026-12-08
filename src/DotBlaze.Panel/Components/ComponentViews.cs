using DotBlaze.Panel;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using ComponentAction = DotBlaze.Actions.Action;

namespace DotBlaze.Components;

/// <summary>Async Blade rendering for an ordinary Live component implementing IHasComponents.</summary>
public static class ComponentViews
{
    static IReadOnlyDictionary<string, string> Errors(LiveComponent owner, string path) => owner.Errors
        .Where(e => e.Key.StartsWith(path + ".", StringComparison.OrdinalIgnoreCase))
        .ToDictionary(e => e.Key[(path.Length + 1)..], e => e.Value[0], StringComparer.OrdinalIgnoreCase);

    public static Task<IHtmlContent> Form(IHtmlHelper html, LiveComponent owner, string name)
    {
        var host = ComponentHost.For(owner);
        var form = host.Forms.GetValueOrDefault(name) ?? throw new ArgumentException("Unknown form.");
        return PanelViews.Schema(html, new SchemaView(form.Schema.Items, host.State.Forms[name], Errors(owner, ComponentHost.FormPath(name)), ComponentHost.FormPath(name))
            { Columns = form.Schema.ColumnCount, IdPrefix = owner.Id });
    }
    public static async Task<IHtmlContent> Schema(IHtmlHelper html, LiveComponent owner, string name)
    {
        var host = ComponentHost.For(owner);
        var schema = host.Schemas.GetValueOrDefault(name) ?? throw new ArgumentException("Unknown schema.");
        var record = schema.Record is null ? null : await schema.Record();
        return await PanelViews.Schema(html, new SchemaView(schema.Schema.Items, new Dictionary<string, string>(), new Dictionary<string, string>())
            { Record = record, Operation = "view", Columns = schema.Schema.ColumnCount, IdPrefix = owner.Id + "-" + name });
    }
    public static Task<IHtmlContent> Infolist(IHtmlHelper html, LiveComponent owner, string name) => Schema(html, owner, name);

    public static async Task<IHtmlContent> Action(LiveComponent owner, string name, string? table = null, string? record = null, string display = "button")
    {
        var host = ComponentHost.For(owner);
        var definitions = table is null ? host.Actions.Values : host.Tables.GetValueOrDefault(table)?.Settings.RecordActionDefinitions.Concat(host.Tables[table].Settings.ToolbarActionDefinitions) ?? [];
        var declared = definitions.FirstOrDefault(a => a.Name == name);
        if (declared is null) throw new ArgumentException("Unknown action.");
        if (declared is DotBlaze.Actions.ActionGroup group)
        {
            var targets = new Dictionary<string, (string? Href, string? Click)>();
            var allowed = new List<ComponentAction>();
            foreach (var child in group.Actions)
            {
                try
                {
                    var (_, item) = await host.ResolveAction(child.Name, table, record);
                    allowed.Add(child); targets[child.Name] = child.UrlResolver is { } url ? (SchemaViews.SafeUrl(url(item)), null) : (null, PanelPage.Call("$components_mount", child.Name, table, record));
                }
                catch (AuthorizationException) { }
            }
            return PanelActions.Render(group.WithActions(allowed), child => targets[child.Name], display);
        }
        try
        {
            var (action, item) = await host.ResolveAction(name, table, record);
            return PanelActions.Render(action, a => a.UrlResolver is { } url ? (SchemaViews.SafeUrl(url(item)), null)
                : (null, PanelPage.Call("$components_mount", a.Name, table, record)), display);
        }
        catch (AuthorizationException) { return HtmlString.Empty; }
    }

    public static async Task<IHtmlContent> Modals(IHtmlHelper html, LiveComponent owner)
    {
        var host = ComponentHost.For(owner);
        if (host.State.Action is not { } name) return HtmlString.Empty;
        var (action, record) = await host.ResolveAction(name, host.State.ActionTable, host.State.ActionRecord);
        var schema = new SchemaView(action.FormSchema.Items, host.State.Forms[ComponentHost.ActionForm], Errors(owner, ComponentHost.FormPath(ComponentHost.ActionForm)), ComponentHost.FormPath(ComponentHost.ActionForm))
            { Record = record, Operation = "action", Columns = action.FormSchema.ColumnCount, IdPrefix = owner.Id };
        return await html.PartialAsync("/Views/Components/Modal.blade.html", new ComponentModalView(owner.Id, action, schema, owner, record));
    }
    public static async Task<IHtmlContent> Table(IHtmlHelper html, LiveComponent owner, string name)
    {
        var host = ComponentHost.For(owner);
        var table = host.Tables.GetValueOrDefault(name) ?? throw new ArgumentException("Unknown table.");
        var state = host.State.Tables[name];
        var page = await table.Read(state);
        return await html.PartialAsync("/Views/Components/Table.blade.html", new ComponentTableView(owner, name, table.Settings, state, page.Records, page.Total, page.Page, page.LastPage, table.Key, page.Details));
    }
    public static async Task<IHtmlContent> Widget(IHtmlHelper html, LiveComponent owner, string name)
    {
        var host = ComponentHost.For(owner);
        var widget = host.Widgets.GetValueOrDefault(name) ?? throw new ArgumentException("Unknown widget.");
        if (!await widget.CanView()) return HtmlString.Empty;
        if (widget.IsLazy && !host.State.LoadedWidgets.Contains(name))
        {
            var placeholder = new TagBuilder("div"); placeholder.AddCssClass("fi-wi-placeholder");
            placeholder.Attributes["data-components-lazy"] = name; placeholder.Attributes["aria-busy"] = "true";
            placeholder.InnerHtml.Append("Loading widget…"); return placeholder;
        }
        if (widget is Widgets.ChartWidget chart && host.State.WidgetFilters.TryGetValue(name, out var filter))
        {
            if (chart.GetFilters()?.ContainsKey(filter) != true) throw new LiveException("Invalid chart filter.");
            chart.Filter = filter;
        }
        await widget.Load();
        var data = new ViewDataDictionary(html.ViewData) { ["ComponentWidgetFilter"] = "Components.WidgetFilters." + name };
        var body = await html.PartialAsync(widget.View ?? PanelViews.Resolve(html, "Widgets", widget.GetType(), widget.ViewName), widget, data);
        var wrapper = new TagBuilder("div");
        wrapper.AddCssClass("fi-wi-live");
        if (PanelShell.PollAttribute(widget.PollingInterval) is { } poll) wrapper.Attributes[poll] = "$refresh";
        wrapper.InnerHtml.AppendHtml(body);
        return wrapper;
    }
}

public sealed record ComponentModalView(string Id, ComponentAction Action, SchemaView Schema, LiveComponent Owner, object? Record);
public sealed record ComponentTableView(LiveComponent Owner, string Name, Tables.ITable Table, ComponentTableState State,
    IReadOnlyList<object> Records, int Total, int Page, int LastPage, Func<object, string> Key, TableDetails Details);
