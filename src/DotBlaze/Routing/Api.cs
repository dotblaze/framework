using Microsoft.EntityFrameworkCore;

namespace DotBlaze;

public sealed record ApiVersion(int Number, DateTimeOffset? Sunset = null, string? Successor = null);

public static partial class Route
{
    public static IReadOnlyList<RouteDefinition> Definitions => Registry.All;
    public static void Version(int number, Action routes, DateTimeOffset? sunset = null, string? successor = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(number);
        if (successor != null && (!Uri.IsWellFormedUriString(successor, UriKind.RelativeOrAbsolute) ||
            successor.Any(c => char.IsControl(c) || c is '<' or '>' or '\\') ||
            !(successor.StartsWith('/') && !successor.StartsWith("//") ||
              Uri.TryCreate(successor, UriKind.Absolute, out var url) && url.Scheme is "http" or "https")))
            throw new ArgumentException("Use a local path or HTTP(S) URL.", nameof(successor));
        var start = Registry.All.Count;
        Prefix("v" + number).Name($"v{number}.").Group(routes);
        foreach (var route in Registry.All.Skip(start))
            route.Version ??= new(number, sunset, successor);
    }
}

public sealed partial class RouteDefinition
{
    public ApiVersion? Version { get; internal set; }
    public string? Identifier => RouteName;
    public IReadOnlyList<string> MiddlewareAliases => EffectiveMiddlewareNames;
}

/// <summary>Only the fields returned by the projection enter the response.</summary>
public sealed class ApiResource<T>(Func<T, object> project) where T : class
{
    public object One(T item) => new { data = project(item) };
    public object Many(IEnumerable<T> items) => new { data = items.Select(project).ToArray() };
    public object Page(Paginator<T> page) => new
    {
        data = page.Items.Select(project).ToArray(),
        meta = new { page.CurrentPage, page.PerPage, page.Total, page.LastPage },
        links = new { previous = page.PreviousPageUrl, next = page.NextPageUrl }
    };
    public static object? WhenLoaded(T item, string navigation, Func<object> render) =>
        DB.Connection().Context.Entry(item).Navigation(navigation).IsLoaded ? render() : null;
}
