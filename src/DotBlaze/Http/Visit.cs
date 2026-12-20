using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze;

/// <summary>Opt-in HTML bootstrap and JSON visits, including a new antiforgery token per visit.</summary>
public static class Visit
{
    public static IActionResult Page(HttpContext context, string component, object props, string script, string version, object? shared = null)
    {
        if (!script.StartsWith('/') || script.StartsWith("//") || script.Contains('\\') || script.Any(char.IsControl))
            throw new ArgumentException("Use a local entry point.");
        var request = context.Request;
        context.Response.Headers.CacheControl = "private, no-store";
        context.Response.Headers.Append("Vary", "X-DotBlaze-Visit");
        var json = request.Headers["X-DotBlaze-Visit"] == "1";
        if (json && request.Headers["X-DotBlaze-Version"] != version) return new StatusCodeResult(409);
        var token = context.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(context).RequestToken;
        var page = new { component, version, props, shared, token, url = $"{request.PathBase}{request.Path}{request.QueryString}" };
        if (json) return new JsonResult(page);
        return new ContentResult
        {
            ContentType = "text/html; charset=utf-8",
            Content = $"""
                <!doctype html><html lang="en"><head><meta charset="utf-8">
                <meta name="viewport" content="width=device-width,initial-scale=1"><title>{WebUtility.HtmlEncode(component)}</title></head>
                <body><main id="app"></main><script id="page" type="application/json">{JsonSerializer.Serialize(page, JsonSerializerOptions.Web)}</script>
                <script type="module" src="{WebUtility.HtmlEncode(script)}"></script></body></html>
                """
        };
    }
}
