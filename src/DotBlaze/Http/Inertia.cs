using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace DotBlaze;

/// <summary>Inertia v2 HTML bootstrap, JSON visits, partial reloads and asset version conflicts.</summary>
public static class Inertia
{
    static void RequireLocal(string path)
    {
        if (!path.StartsWith('/') || path.StartsWith("//") || path.Contains('\\') || path.Any(char.IsControl))
            throw new ArgumentException("Use an application-local path.");
    }

    public static IActionResult SeeOther(HttpContext context, string path)
    {
        RequireLocal(path);
        context.Response.Headers.Location = path;
        return new StatusCodeResult(StatusCodes.Status303SeeOther);
    }

    /// <summary>Resolve props after checking the version so that a reload preserves pending flash data.</summary>
    public static IActionResult Page(HttpContext context, string component, Func<object> props, string script, string version)
    {
        RequireLocal(script);
        var request = context.Request;
        var headers = context.Response.Headers;
        headers.CacheControl = "private, no-store";
        headers.Append("Vary", "X-Inertia");
        var visit = request.Headers["X-Inertia"] == "true";
        var url = request.GetEncodedPathAndQuery();
        RequireLocal(url);
        if (visit && HttpMethods.IsGet(request.Method) && request.Headers["X-Inertia-Version"] is { Count: > 0 } supplied &&
            supplied != version)
        {
            headers["X-Inertia-Location"] = url;
            return new StatusCodeResult(StatusCodes.Status409Conflict);
        }

        var values = JsonSerializer.SerializeToNode(props(), JsonSerializerOptions.Web)!.AsObject();
        if (visit && request.Headers["X-Inertia-Partial-Component"] == component)
        {
            var only = request.Headers.GetCommaSeparatedValues("X-Inertia-Partial-Data");
            var except = request.Headers.GetCommaSeparatedValues("X-Inertia-Partial-Except");
            foreach (var key in values.Select(pair => pair.Key).ToArray())
                if (key != "errors" && (except.Contains(key) || only.Length > 0 && !only.Contains(key)))
                    values.Remove(key);
        }
        values["errors"] ??= new System.Text.Json.Nodes.JsonObject();
        values["csrfToken"] = context.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(context).RequestToken;
        var page = new { component, props = values, url, version, encryptHistory = true, clearHistory = false };
        if (visit)
        {
            headers["X-Inertia"] = "true";
            return new JsonResult(page, JsonSerializerOptions.Web);
        }
        var data = WebUtility.HtmlEncode(JsonSerializer.Serialize(page, JsonSerializerOptions.Web));
        return new ContentResult
        {
            ContentType = "text/html; charset=utf-8",
            Content = $"""
                <!doctype html><html lang="en"><head><meta charset="utf-8">
                <meta name="viewport" content="width=device-width,initial-scale=1"><title>{WebUtility.HtmlEncode(component)}</title></head>
                <body><main id="app" data-page="{data}"></main>
                <script type="module" src="{WebUtility.HtmlEncode(script)}"></script></body></html>
                """
        };
    }
}
