using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace DotBlaze;

/// <summary>Base controller with Laravel-style redirect helpers (Back, With, WithErrors, WithInput, Intended).</summary>
public abstract class BaseController : Controller
{
    /// <summary>Go back to the previous page (local Referer header), or <paramref name="fallback"/>.</summary>
    protected RedirectWith Back(string fallback = "/") => new(RequestExtensions.PreviousUrl(HttpContext, fallback), TempData, HttpContext);

    /// <summary>Gate check for the current user (Laravel's <c>$this->authorize()</c>); throws <see cref="AuthorizationException"/> → 403.</summary>
    protected Task Authorize(string ability, params object?[] arguments) => Gate.Authorize(ability, arguments);

    protected RedirectWith RedirectTo(string url) => new(url, TempData, HttpContext);

    protected RedirectWith RedirectRoute(string name, object? values = null) => new(Url.Route(name, values), TempData, HttpContext);

    /// <summary>To the URL the user was heading to before being redirected to login, or <paramref name="fallback"/>.</summary>
    protected RedirectWith Intended(string fallback = "/")
    {
        var intended = TempData[Flash.Intended] as string;
        return new(intended is not null && Url.IsLocalUrl(intended) ? intended : fallback, TempData, HttpContext);
    }
}

public sealed class RedirectWith(string url, ITempDataDictionary tempData, HttpContext context) : IActionResult
{
    public string Url => url;

    /// <summary>Flash data for the next request (read via TempData[key]).</summary>
    public RedirectWith With(string key, object? value)
    {
        tempData[key] = value is null or string or int or bool ? value : value.ToString();
        Flash.Track(tempData, key);
        return this;
    }

    public RedirectWith WithErrors(object errors)
    {
        var current = Flash.Errors(tempData);
        foreach (var (key, value) in Naming.ToDictionary(errors))
            current[key] = value switch { string s => [s], IEnumerable<string> many => [.. many], _ => [value?.ToString() ?? ""] };
        Flash.SetErrors(tempData, current);
        return this;
    }

    public RedirectWith WithInput()
    {
        Flash.SetOld(tempData, Flash.InputOf(context.Request));
        return this;
    }

    public Task ExecuteResultAsync(ActionContext context) => new RedirectResult(url).ExecuteResultAsync(context);
}

/// <summary>Flash storage (errors, old input) in TempData.</summary>
internal static class Flash
{
    public const string ErrorsKey = "_errors", OldKey = "_old", Intended = "url.intended", FlashedKey = "_flashed";

    /// <summary>Remember a With() key so it expires after the next request even if nobody reads it.</summary>
    public static void Track(ITempDataDictionary tempData, string key)
    {
        var keys = tempData.Peek(FlashedKey) is string json ? JsonSerializer.Deserialize<List<string>>(json)! : [];
        if (!keys.Contains(key)) keys.Add(key);
        tempData[FlashedKey] = JsonSerializer.Serialize(keys);
    }

    /// <summary>
    /// Mark the flash data from the previous request for deletion, like Laravel: it lives for exactly one request,
    /// read or not. Values set again during this request are kept (setting a TempData value un-marks it).
    /// </summary>
    public static void ExpirePrevious(ITempDataDictionary tempData)
    {
        if (tempData.Peek(FlashedKey) is string json)
            foreach (var key in JsonSerializer.Deserialize<List<string>>(json)!) _ = tempData[key];
        _ = tempData[FlashedKey];
        _ = tempData[ErrorsKey];
        _ = tempData[OldKey];
    }

    // Like Laravel: sensitive fields are not returned as old input.
    static readonly string[] Excluded = ["password", "password_confirmation", "__RequestVerificationToken", "_method"];

    // consume: true marks the value for deletion after this request (flash data lives for one request);
    // false only peeks, for merging new errors into the ones set earlier in the same request.
    public static Dictionary<string, string[]> Errors(ITempDataDictionary tempData, bool consume = false) =>
        Read<Dictionary<string, string[]>>(consume ? tempData[ErrorsKey] : tempData.Peek(ErrorsKey)) ?? new(StringComparer.OrdinalIgnoreCase);

    public static void SetErrors(ITempDataDictionary tempData, Dictionary<string, string[]> errors) =>
        tempData[ErrorsKey] = JsonSerializer.Serialize(errors);

    public static Dictionary<string, string> Old(ITempDataDictionary tempData, bool consume = false) =>
        Read<Dictionary<string, string>>(consume ? tempData[OldKey] : tempData.Peek(OldKey)) ?? new(StringComparer.OrdinalIgnoreCase);

    public static void SetOld(ITempDataDictionary tempData, Dictionary<string, string> input) =>
        tempData[OldKey] = JsonSerializer.Serialize(input);

    public static Dictionary<string, string> InputOf(HttpRequest request) => request.HasFormContentType
        ? request.Form.Where(f => !Excluded.Contains(f.Key, StringComparer.OrdinalIgnoreCase) && !f.Key.Contains("password", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(f => f.Key, f => f.Value.ToString(), StringComparer.OrdinalIgnoreCase)
        : [];

    static T? Read<T>(object? json) where T : class
    {
        if (json is not string s) return null;
        var parsed = JsonSerializer.Deserialize<T>(s);
        // Keys ignore case and underscores: Errors("first_name") matches "FirstName".
        return parsed switch
        {
            Dictionary<string, string[]> d => new Dictionary<string, string[]>(d.ToDictionary(k => Naming.Normalize(k.Key), k => k.Value)) as T,
            Dictionary<string, string> d => new Dictionary<string, string>(d.ToDictionary(k => Naming.Normalize(k.Key), k => k.Value)) as T,
            _ => parsed,
        };
    }
}

public static class RequestExtensions
{
    /// <summary>
    /// True while a "precognitive" route validates without running its action. Use it in <c>Rules</c> to leave out slow rules.
    /// </summary>
    public static bool IsPrecognitive(this HttpRequest request) => Precognition.Of(request.HttpContext)?.Active == true;

    /// <summary>True if the client asks for JSON (Accept: application/json or XMLHttpRequest).</summary>
    public static bool WantsJson(this HttpRequest request) =>
        request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase)
        || request.Headers.XRequestedWith == "XMLHttpRequest";

    /// <summary>Uploaded file from the form, or null.</summary>
    public static IFormFile? File(this HttpRequest request, string name) =>
        request.HasFormContentType ? request.Form.Files.GetFile(name) : null;

    /// <summary>
    /// True if the matched route's name matches any pattern, where <c>*</c> matches anything, like Laravel's <c>routeIs</c>:
    /// <c>Request.RouteIs("admin.*")</c>, <c>Request.RouteIs("posts.index", "posts.show")</c>.
    /// </summary>
    public static bool RouteIs(this HttpRequest request, params string[] patterns) => RouteNames.Is(request.HttpContext, patterns);

    /// <summary>Name of the matched route, or null when the route has no name.</summary>
    public static string? RouteName(this HttpRequest request) => RouteNames.Current(request.HttpContext);

    internal static string PreviousUrl(HttpContext context, string fallback)
    {
        var referer = context.Request.Headers.Referer.ToString();
        if (Uri.TryCreate(referer, UriKind.Absolute, out var uri) && uri.Host == context.Request.Host.Host)
            return uri.PathAndQuery;
        return fallback;
    }
}

public static class UrlHelperExtensions
{
    /// <summary>URL of a named route: <c>Url.Route("posts.show", new { post = 1 })</c>.</summary>
    public static string Route(this IUrlHelper url, string name, object? values = null) =>
        url.RouteUrl(name, values) ?? throw new InvalidOperationException($"Route '{name}' does not exist or is missing parameters.");
}
