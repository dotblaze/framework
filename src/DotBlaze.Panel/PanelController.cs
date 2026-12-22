using Microsoft.AspNetCore.Mvc;

namespace DotBlaze.Panel;

public sealed class PanelController(PanelRuntime runtime) : BaseController
{
    (string Panel, string Page) Current()
    {
        var parts = (Route.CurrentRouteName() ?? "").Split('.', 3);
        if (parts.Length != 3 || parts[0] != "panel") throw new AuthorizationException();
        return (parts[1], Request.Method == "POST" && parts[2].EndsWith(".save") ? parts[2][..^5] : parts[2]);
    }
    IActionResult Render(PanelView model) => View("/Views/Panel/Index.blade.html", model);
    public async Task<IActionResult> Index() => Render(await runtime.Build(Current().Panel));
    /// <summary>A custom page (Panel.Pages).</summary>
    public async Task<IActionResult> Page() { var current = Current(); return Render(await runtime.BuildPage(current.Panel, current.Page)); }
    public IActionResult Unknown() => throw new AuthorizationException();

    public async Task<IActionResult> GlobalSearch(string? term = null)
    {
        Response.Headers.CacheControl = "private, no-store";
        term = term?.Trim();
        if (term is not { Length: >= 2 and <= 100 }) return BadRequest();
        var results = await runtime.SearchAll(Current().Panel, term);
        return Json(results.Select(r => new { resource = r.Resource, title = r.Title, url = Url.Content("~" + r.Url) }));
    }

    public async Task<IActionResult> Show(string? record = null, string search = "", string sort = "", string direction = "asc", int page = 1)
    {
        if (direction is not ("asc" or "desc")) return BadRequest();
        runtime.SetParents(runtime.RequestParents());
        var current = Current();
        var filters = Request.Query.Where(q => q.Key.StartsWith("filter.", StringComparison.Ordinal)).ToDictionary(q => q.Key[7..], q => q.Value.ToString());
        try { return Render(await runtime.Build(current.Panel, current.Page, record, search, sort, direction == "desc", page, filters)); }
        catch (ArgumentException) { return BadRequest(); }
    }
    public async Task<IActionResult> Submit(string? record = null)
    {
        runtime.SetParents(runtime.RequestParents());
        var current = Current();
        var (options, resource, route, page) = await runtime.Resolve(current.Panel, current.Page);
        if (route.Operation == "delete")
        {
            await resource.Delete(record ?? throw new ArgumentException("A record is required."), runtime.DeleteActions(options, resource));
            return RedirectTo(Url.Content("~" + options.ResourceUrl(resource))).With("panel.status", "Record deleted.");
        }
        if (route.Operation is not ("create" or "edit") || !Request.HasFormContentType) return BadRequest();
        var id = route.Operation == "create" ? null : record;
        var form = await resource.Save(id, await Request.ReadFormAsync(), page);
        if (form.Errors.Count == 0)
            return RedirectTo(Url.Content("~" + options.ResourceUrl(resource))).With("panel.status", id is null ? "Record created." : "Record updated.");
        Response.StatusCode = 422;
        var model = await runtime.Build(current.Panel, current.Page, record);
        model.Form = form;
        return Render(model);
    }
    public async Task<IActionResult> Asset(string asset)
    {
        var options = runtime.Options(Current().Panel);
        if (!options.HasAccountPages) await runtime.Navigation(options);
        var panel = typeof(PanelPackageProvider).Assembly;
        var ui = typeof(UI.UiProvider).Assembly;
        var type = asset.EndsWith(".js", StringComparison.Ordinal) ? "text/javascript; charset=utf-8" : "text/css; charset=utf-8";
        var stream = asset switch
        {
            "panel.bundle.js" or "panel.js" => panel.GetManifestResourceStream("DotBlaze.Panel.assets.panel.bundle.js"),
            "panel.esm.js" => panel.GetManifestResourceStream("DotBlaze.Panel.assets.panel.esm.js"),
            "panel.bundle.css" or "panel.css" => panel.GetManifestResourceStream("DotBlaze.Panel.assets.panel.bundle.css"),
            "themes.css" => panel.GetManifestResourceStream("DotBlaze.Panel.assets.themes.css"),
            "ui.css" => ui.GetManifestResourceStream("DotBlaze.UI.assets.ui.css"),
            "search.js" => panel.GetManifestResourceStream("DotBlaze.Panel.assets.search.js"),
            _ => null
        };
        return stream is null ? NotFound() : File(stream, type);
    }
}
