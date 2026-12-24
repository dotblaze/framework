using Microsoft.AspNetCore.Mvc;

namespace DotBlaze;

public static partial class Route
{
    public static RouteDefinition Redirect(string pattern, string destination, int status = 302)
    {
        if (!destination.StartsWith('/') || destination.StartsWith("//") || destination.Contains('\\') || destination.Any(char.IsControl))
            throw new ArgumentException("A local path beginning with / is required.", nameof(destination));
        if (status is not (301 or 302 or 307 or 308)) throw new ArgumentOutOfRangeException(nameof(status));
        var route = Get<StaticRouteController>(pattern, c => c.Send);
        route.Render = c => new LocalRedirectResult("~" + destination, status is 301 or 308, status is 307 or 308);
        return route;
    }

    public static RouteDefinition View(string pattern, string view, object? model = null)
    {
        var route = Get<StaticRouteController>(pattern, c => c.Send);
        route.Render = c => c.View(view, model);
        return route;
    }

    public static RouteDefinition Fallback<TController>(Func<TController, Delegate> action) where TController : ControllerBase
    {
        var route = Get("/{**unmatched}", action);
        route.IsFallback = true;
        return route;
    }

    public static RouteDefinition Fallback()
    {
        var route = Fallback<StaticRouteController>(c => c.Send);
        route.Render = c => route.EffectiveMiddlewareNames.Contains("api")
            ? c.NotFound(new { message = "Not found." }) : c.NotFound();
        return route;
    }
}

public sealed class StaticRouteController : BaseController
{
    public IActionResult Send() => HttpContext.GetEndpoint()?.Metadata.GetMetadata<RouteDefinition>()?.Render?.Invoke(this) ?? NotFound();
}

public sealed partial class RouteDefinition
{
    internal bool IsFallback { get; set; }
    internal Func<StaticRouteController, IActionResult>? Render { get; set; }
    internal sealed record Binding(string Token, string Column, Func<string, Task<object>> Find, Func<object, string> Format);
    internal Dictionary<string, Binding> Bindings { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal string MatchPattern => Bindings.Aggregate(Pattern, (path, b) => path.Replace(b.Value.Token, "{" + b.Key + "}"));

    /// <summary>Bind a {post:slug} token to an application-defined unique string property.</summary>
    public RouteDefinition Bind<T>(string parameter, Expression<Func<T, string>> column) where T : Model<T>, new()
    {
        if (column.Body is not MemberExpression { Member: PropertyInfo property, Expression: ParameterExpression }
            || !Action.GetParameters().Any(p => p.Name == parameter && p.ParameterType == typeof(T)))
            throw new ArgumentException("Use a direct string property and a matching model parameter.");
        var token = "{" + parameter + ":" + property.Name.ToLowerInvariant() + "}";
        if (!Pattern.Contains(token)) throw new ArgumentException($"Missing route token {token}.");
        var read = column.Compile();
        Bindings.Add(parameter, new(token, property.Name, async value =>
        {
            var predicate = Expression.Lambda<Func<T, bool>>(Expression.Equal(column.Body, Expression.Constant(value)), column.Parameters);
            var matches = await Model<T>.Where(predicate).Take(2).Get();
            return matches.Count == 1 ? matches[0] : throw new ModelNotFoundException(typeof(T), value);
        }, value => value is T model ? read(model) : value.ToString()!));
        return this;
    }
}
