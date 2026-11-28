using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Routing;

namespace DotBlaze;

/// <summary>
/// Base Razor view with Blade-style helpers. Use it in _ViewImports: <c>@inherits DotBlaze.DotBlazePage&lt;TModel&gt;</c>.
/// </summary>
public abstract class DotBlazePage<TModel> : RazorPage<TModel>
{
    /// <summary>URL of a named route.</summary>
    public string Route(string name, object? values = null) =>
        Context.GetEndpoint() is null
            // No matched route (an error page for an unknown URL): MVC's URL helper needs one, DotBlaze's generator does not.
            ? Context.RequestServices.GetRequiredService<UrlGenerator>().Route(name, values, absolute: false)
            : Context.RequestServices.GetRequiredService<IUrlHelperFactory>().GetUrlHelper(ViewContext).Route(name, values)!;

    /// <summary>
    /// True if the current route's name matches any pattern, where <c>*</c> matches anything, like Laravel's <c>request()->routeIs()</c>.
    /// For active menu links: <c>class="@(RouteIs("posts.*") ? "active" : "")"</c>.
    /// </summary>
    public bool RouteIs(params string[] patterns) => RouteNames.Is(Context, patterns);

    /// <summary>
    /// Hidden CSRF token input, like Blade's @csrf. Required in every POST form with an explicit action
    /// attribute (the form tag helper only adds a token when the action is omitted or uses asp-* attributes).
    /// </summary>
    public IHtmlContent Csrf()
    {
        var tokens = Context.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(Context);
        return new HtmlString($"<input type=\"hidden\" name=\"{tokens.FormFieldName}\" value=\"{HtmlEncoder.Default.Encode(tokens.RequestToken!)}\" />");
    }

    /// <summary>Method spoofing for HTML forms: @Method("PUT"), @Method("DELETE").</summary>
    public IHtmlContent Method(string verb) =>
        new HtmlString($"<input type=\"hidden\" name=\"_method\" value=\"{HtmlEncoder.Default.Encode(verb.ToUpperInvariant())}\" />");

    /// <summary>Previous input after a failed validation.</summary>
    public string? Old(string field, object? fallback = null) =>
        Flash.Old(TempData, consume: true).TryGetValue(Naming.Normalize(field), out var value) ? value : fallback?.ToString();

    public IReadOnlyList<string> Errors(string field) =>
        Flash.Errors(TempData, consume: true).TryGetValue(Naming.Normalize(field), out var messages) ? messages : [];

    /// <summary>First error message for a field, or null.</summary>
    public string? Error(string field) => Errors(field).FirstOrDefault();

    /// <summary>Gate check for the current user: <c>@if (await Can("update", post)) { ... }</c>.</summary>
    public Task<bool> Can(string ability, params object?[] arguments) => Gate.Allows(ability, arguments);
    public Task<bool> Cannot(string ability, params object?[] arguments) => Gate.Denies(ability, arguments);

    public bool HasErrors() => Flash.Errors(TempData, consume: true).Count > 0;

    BladeRuntime? blade;

    /// <summary>Runtime support for Blade views (.blade.html); used by the generated code.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public BladeRuntime Blade => blade ??= new BladeRuntime(this, Error, PushWriter, PopWriter);

    /// <summary>The current loop inside a Blade <c>@foreach</c> or <c>@forelse</c>, like Blade's <c>$loop</c>.</summary>
    public BladeLoop Loop => Blade.Loop ?? throw new InvalidOperationException("Loop is only available inside @foreach or @forelse.");
}
