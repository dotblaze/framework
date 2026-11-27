using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;

namespace DotBlaze;

/// <summary>Renders a Razor view to a string (mail bodies). Only registered in the web application.</summary>
public interface IViewRenderer
{
    Task<string> Render(string view, object? model = null);
}

internal sealed class ViewRenderer(IRazorViewEngine engine, ITempDataProvider tempData, IHttpContextAccessor accessor) : IViewRenderer
{
    /// <summary>Is there a view with this name (e.g. <c>errors/404</c>)?</summary>
    internal bool Exists(string view)
    {
        var http = accessor.HttpContext ?? new DefaultHttpContext { RequestServices = ServiceScope.Current };
        var action = new ActionContext(http, http.GetRouteData() ?? new RouteData(), new ActionDescriptor());
        return engine.FindView(action, view, isMainPage: false).Success;
    }

    public async Task<string> Render(string view, object? model = null)
    {
        // Outside a request (queue worker), a blank context with the current scope's services.
        var http = accessor.HttpContext ?? new DefaultHttpContext { RequestServices = ServiceScope.Current };
        var action = new ActionContext(http, http.GetRouteData() ?? new RouteData(), new ActionDescriptor());

        // Not a main page: _ViewStart (and so the site layout) is not applied to mail views.
        var found = view.StartsWith('/') || view.StartsWith("~/")
            ? engine.GetView(null, view, isMainPage: false)
            : engine.FindView(action, view, isMainPage: false);
        if (!found.Success)
            throw new InvalidOperationException($"View '{view}' was not found. Searched: {string.Join(", ", found.SearchedLocations)}");

        await using var writer = new StringWriter();
        var data = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary()) { Model = model };
        var context = new ViewContext(action, found.View, data, new TempDataDictionary(http, tempData), writer, new HtmlHelperOptions());
        await found.View.RenderAsync(context);
        return writer.ToString();
    }
}
