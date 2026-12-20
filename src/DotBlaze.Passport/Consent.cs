using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;

namespace DotBlaze.Passport;

public static class Consent
{
    /// <summary>Map on the OpenIddict authorization endpoint. Resolve the subject from the authenticated host session.</summary>
    public static async Task Handle(HttpContext context, IAntiforgery csrf, Func<Task<string?>> subject,
        Func<string, string, IEnumerable<string>, Task<bool>> authorized)
    {
        var request = context.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("Missing authorization request.");
        var user = await subject();
        if (string.IsNullOrEmpty(user)) { context.Response.StatusCode = 401; return; }
        var client = request.ClientId!;
        var scopes = request.GetScopes();
        const string scheme = OpenIddictServerAspNetCoreDefaults.AuthenticationScheme;
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'; form-action 'self'";
        if (!await authorized(user, client, scopes)) { await context.ForbidAsync(scheme); return; }
        if (HttpMethods.IsGet(context.Request.Method))
        {
            var tokens = csrf.GetAndStoreTokens(context);
            string Hidden(string name, string value) =>
                $"<input type=\"hidden\" name=\"{WebUtility.HtmlEncode(name)}\" value=\"{WebUtility.HtmlEncode(value)}\">";
            var fields = string.Concat(context.Request.Query.Where(p => p.Key != "decision" && p.Key != tokens.FormFieldName)
                .SelectMany(p => p.Value.Select(value => Hidden(p.Key, value ?? ""))));
            context.Response.ContentType = "text/html; charset=utf-8";
            await context.Response.WriteAsync($"""
                <!doctype html><html lang="en"><title>Authorize access</title>
                <h1>Allow {WebUtility.HtmlEncode(client)}?</h1><p>Account {WebUtility.HtmlEncode(user)}</p>
                <p>Requested permissions — {WebUtility.HtmlEncode(string.Join(", ", scopes))}</p>
                <form method="post" action="{WebUtility.HtmlEncode(context.Request.PathBase + context.Request.Path)}">
                {fields}{Hidden(tokens.FormFieldName, tokens.RequestToken!)}
                <button name="decision" value="no">Deny</button><button name="decision" value="yes">Allow</button></form></html>
                """);
            return;
        }
        if (!HttpMethods.IsPost(context.Request.Method) || !await csrf.IsRequestValidAsync(context))
        { context.Response.StatusCode = 400; return; }
        if (context.Request.Form["decision"] != "yes") { await context.ForbidAsync(scheme); return; }
        var identity = new ClaimsIdentity(scheme);
        identity.SetClaim(OpenIddictConstants.Claims.Subject, user);
        var principal = new ClaimsPrincipal(identity);
        principal.SetScopes(scopes);
        await context.SignInAsync(scheme, principal);
    }
}
