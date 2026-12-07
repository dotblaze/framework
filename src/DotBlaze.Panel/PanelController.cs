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
    /// <summary>A custom page (Panel.Pages).</summary>
    public async Task<IActionResult> Page() { var current = Current(); return Render(await runtime.BuildPage(current.Panel, current.Page)); }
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
        var panel = typeof(PanelPackageProvider).Assembly;
        var ui = typeof(UI.UiProvider).Assembly;
        // panel.css and panel.js are the area files under assets/css and assets/js, joined in name order.
        string? Bundle(string prefix) => panel.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal)
            .Select(n => { using var reader = new StreamReader(panel.GetManifestResourceStream(n)!); return reader.ReadToEnd(); }) is var parts && parts.Any() ? string.Join("\n", parts) : null;
        var type = asset.EndsWith(".js", StringComparison.Ordinal) ? "text/javascript; charset=utf-8" : "text/css; charset=utf-8";
        if (asset == "panel.css" && Bundle("DotBlaze.Panel.assets.css.") is { } css) return Content(css, type);
        if (asset == "panel.js" && Bundle("DotBlaze.Panel.assets.js.") is { } js) return Content(js, type);
        // The DotBlaze.UI styles, scripts and vendor libraries the panel's fields and widgets use.
        var stream = asset switch
        {
            "ui.css" or "ui-components.js" or "ui-combobox.js" or "ui-widgets.js" => ui.GetManifestResourceStream("DotBlaze.UI.assets." + asset),
            _ when asset.StartsWith("vendor.", StringComparison.Ordinal) && asset[7..] is var file && UI.UiProvider.VendorFiles.Contains(file)
                => ui.GetManifestResourceStream("DotBlaze.UI.vendor." + file),
            _ => null
        };
        return stream is null ? NotFound() : File(stream, type);
    }
}
