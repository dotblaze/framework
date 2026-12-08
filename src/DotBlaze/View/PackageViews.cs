using Microsoft.AspNetCore.Mvc.Razor;

namespace DotBlaze;

/// <summary>
/// Package views, like Laravel's <c>view('courier::welcome')</c>: <c>"courier::welcome"</c> (or <c>"courier::mail.receipt"</c>)
/// is <c>resources/views/vendor/courier/welcome.blade.html</c>. A package ships these in a Razor class library; the application
/// overrides one by putting its own file at the same path (the application's views take precedence).
/// </summary>
public sealed class PackageViewLocationExpander : IViewLocationExpander
{
    public void PopulateValues(ViewLocationExpanderContext context) { }

    public IEnumerable<string> ExpandViewLocations(ViewLocationExpanderContext context, IEnumerable<string> viewLocations)
    {
        if (Path(context.ViewName) is { } path) return [path];
        var name = BladeRuntime.ViewName(context.ViewName);
        return name == context.ViewName ? viewLocations : viewLocations.Select(location => location.Replace("{0}", name));
    }

    /// <summary>"courier::mail.receipt" → "/resources/views/vendor/courier/mail/receipt.blade.html"; null for other names.</summary>
    public static string? Path(string viewName)
    {
        var at = viewName.IndexOf("::", StringComparison.Ordinal);
        if (at <= 0) return null;
        var name = viewName[(at + 2)..].Replace('.', '/');
        return $"/resources/views/vendor/{viewName[..at]}/{name}.blade.html";
    }
}
