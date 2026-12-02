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
    IActionResult Render(PanelView model) => View("/Views/Panel/Index.cshtml", model);
    public async Task<IActionResult> Index() => Render(await runtime.Build(Current().Panel));
    public IActionResult Unknown() => throw new AuthorizationException();

    public async Task<IActionResult> Show(string? record = null, string search = "", string sort = "", string direction = "asc", int page = 1)
    {
        if (direction is not ("asc" or "desc")) return BadRequest();
        var current = Current();
        var filters = Request.Query.Where(q => q.Key.StartsWith("filter.", StringComparison.Ordinal)).ToDictionary(q => q.Key[7..], q => q.Value.ToString());
        try { return Render(await runtime.Build(current.Panel, current.Page, record, search, sort, direction == "desc", page, filters)); }
        catch (ArgumentException) { return BadRequest(); }
    }
    public async Task<IActionResult> Submit(string? record = null)
    {
        var current = Current();
        var (options, resource, route, page) = await runtime.Resolve(current.Panel, current.Page);
        if (route.Operation == "delete")
        {
            await resource.Delete(record ?? throw new ArgumentException("A record is required."));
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
        await runtime.Navigation(runtime.Options(Current().Panel));
        var stream = asset switch
        {
            "panel.css" => typeof(PanelPackageProvider).Assembly.GetManifestResourceStream("DotBlaze.Panel.assets.panel.css"),
            "panel.js" => typeof(PanelPackageProvider).Assembly.GetManifestResourceStream("DotBlaze.Panel.assets.panel.js"),
            "ui.css" => typeof(UI.UiProvider).Assembly.GetManifestResourceStream("DotBlaze.UI.assets.ui.css"),
            _ => null
        };
        return stream is null ? NotFound() : File(stream, asset == "panel.js" ? "text/javascript; charset=utf-8" : "text/css; charset=utf-8");
    }
}
