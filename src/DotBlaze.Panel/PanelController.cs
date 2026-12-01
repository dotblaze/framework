using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Panel;

public sealed class PanelView
{
    public required string Title { get; init; }
    public required IReadOnlyList<Resource> Navigation { get; init; }
    public Resource? Resource { get; init; }
    public ResourcePage? Page { get; init; }
    public ResourceForm? Form { get; init; }
    public string Mode { get; init; } = "index";
    public string Search { get; init; } = "";
    public string Sort { get; init; } = "";
    public bool Descending { get; init; }
    public bool CanCreate { get; init; }
}

public sealed class PanelController(PanelOptions options) : BaseController
{
    async Task<List<Resource>> Navigation()
    {
        if (!await options.CanAccess(HttpContext)) throw new AuthorizationException();
        var resources = new List<Resource>();
        foreach (var type in options.Resources)
        {
            var resource = (Resource)HttpContext.RequestServices.GetRequiredService(type);
            if (await resource.CanView()) resources.Add(resource);
        }
        return resources;
    }

    async Task<(List<Resource> Navigation, Resource Resource)> Resolve(string slug)
    {
        var navigation = await Navigation();
        var resource = navigation.FirstOrDefault(r => r.Slug == slug);
        if (resource is null) throw new AuthorizationException();
        return (navigation, resource);
    }

    IActionResult Render(PanelView model) => View("/Views/Panel/Index.cshtml", model);

    public async Task<IActionResult> Index() => Render(new() { Title = options.Title, Navigation = await Navigation() });

    public async Task<IActionResult> List(string resource, string search = "", string sort = "", string direction = "asc", int page = 1)
    {
        var (navigation, current) = await Resolve(resource);
        if (page < 1 || page > 1000000 || search.Length > 200 ||
            direction is not ("asc" or "desc") || (sort.Length > 0 && !current.Columns.Any(c => c.Name == sort && c.Sortable)))
            return BadRequest();
        return Render(new() { Title = options.Title, Navigation = navigation, Resource = current,
            Mode = "list", Page = await current.List(search.Trim(), sort, direction == "desc", page),
            Search = search, Sort = sort, Descending = direction == "desc", CanCreate = await current.CanCreate() });
    }

    public async Task<IActionResult> Create(string resource)
    {
        var (navigation, current) = await Resolve(resource);
        if (!await current.CanCreate()) throw new AuthorizationException();
        return Render(new() { Title = options.Title, Navigation = navigation, Resource = current, Mode = "create",
            Form = new(null, new Dictionary<string, string>(), new Dictionary<string, string>()) });
    }

    public Task<IActionResult> Store(string resource) => Save(resource, null);
    public Task<IActionResult> Update(string resource, long id) => Save(resource, id);

    async Task<IActionResult> Save(string slug, long? id)
    {
        var (navigation, current) = await Resolve(slug);
        if (!Request.HasFormContentType) return BadRequest();
        var form = await current.Save(id, await Request.ReadFormAsync());
        if (form.Errors.Count == 0)
            return RedirectTo(Url.Content("~/admin/" + current.Slug)).With("panel.status", id is null ? "Record created." : "Record updated.");
        Response.StatusCode = 422;
        return Render(new() { Title = options.Title, Navigation = navigation, Resource = current,
            Mode = id is null ? "create" : "edit", Form = form });
    }

    public async Task<IActionResult> Edit(string resource, long id)
    {
        var (navigation, current) = await Resolve(resource);
        return Render(new() { Title = options.Title, Navigation = navigation, Resource = current, Mode = "edit", Form = await current.Edit(id) });
    }

    public async Task<IActionResult> ConfirmDelete(string resource, long id)
    {
        var (navigation, current) = await Resolve(resource);
        return Render(new() { Title = options.Title, Navigation = navigation, Resource = current, Mode = "delete", Form = await current.ConfirmDelete(id) });
    }

    public async Task<IActionResult> Delete(string resource, long id)
    {
        var (_, current) = await Resolve(resource);
        await current.Delete(id);
        return RedirectTo(Url.Content("~/admin/" + current.Slug)).With("panel.status", "Record deleted.");
    }

    public async Task<IActionResult> Asset(string asset)
    {
        await Navigation();
        var stream = asset switch
        {
            "panel.css" => typeof(PanelProvider).Assembly.GetManifestResourceStream("DotBlaze.Panel.assets.panel.css"),
            "ui.css" => typeof(UI.UiProvider).Assembly.GetManifestResourceStream("DotBlaze.UI.assets.ui.css"),
            _ => null,
        };
        return stream is null ? NotFound() : File(stream, "text/css; charset=utf-8");
    }
}
