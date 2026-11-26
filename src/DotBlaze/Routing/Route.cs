using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace DotBlaze;

/// <summary>
/// Laravel-style route definitions to MVC controllers: <c>Route.Get&lt;PostController&gt;("/posts/{post}", c => c.Show)</c>.
/// Called from a provider (RouteServiceProvider) during Boot.
/// </summary>
public static class Route
{
    static RouteRegistry Registry => Facade.Resolve<RouteRegistry>();

    public static RouteDefinition Get<TController>(string pattern, Func<TController, Delegate> action) where TController : ControllerBase =>
        Registry.Add(["GET", "HEAD"], pattern, typeof(TController), ActionOf(action));
    public static RouteDefinition Post<TController>(string pattern, Func<TController, Delegate> action) where TController : ControllerBase =>
        Registry.Add(["POST"], pattern, typeof(TController), ActionOf(action));
    public static RouteDefinition Put<TController>(string pattern, Func<TController, Delegate> action) where TController : ControllerBase =>
        Registry.Add(["PUT"], pattern, typeof(TController), ActionOf(action));
    public static RouteDefinition Patch<TController>(string pattern, Func<TController, Delegate> action) where TController : ControllerBase =>
        Registry.Add(["PATCH"], pattern, typeof(TController), ActionOf(action));
    public static RouteDefinition Delete<TController>(string pattern, Func<TController, Delegate> action) where TController : ControllerBase =>
        Registry.Add(["DELETE"], pattern, typeof(TController), ActionOf(action));

    /// <summary>
    /// Resource route: index, create, store, show, edit, update, destroy (only those present on the controller).
    /// Route parameter = singular form of the last path segment, e.g. "/posts" → {post}; route names "posts.index", etc.
    /// </summary>
    public static void Resource<TController>(string path, string? parameter = null) where TController : ControllerBase
    {
        var trimmed = path.TrimEnd('/');
        var segment = trimmed[(trimmed.LastIndexOf('/') + 1)..];
        var param = "{" + (parameter ?? Naming.Singular(segment)) + "}";
        string[][] actions =
        [
            ["Index", "GET", ""], ["Create", "GET", "/create"], ["Store", "POST", ""],
            ["Show", "GET", $"/{param}"], ["Edit", "GET", $"/{param}/edit"],
            ["Update", "PUT", $"/{param}"], ["Update", "PATCH", $"/{param}"], ["Destroy", "DELETE", $"/{param}"],
        ];

        foreach (var a in actions)
        {
            var method = typeof(TController).GetMethods(BindingFlags.Public | BindingFlags.Instance).FirstOrDefault(m => m.Name == a[0]);
            if (method is null) continue;
            string[] verbs = a[1] == "GET" ? ["GET", "HEAD"] : [a[1]];
            var route = Registry.Add(verbs, trimmed + a[2], typeof(TController), method);
            if (a[1] != "PATCH") route.Name($"{segment}.{a[0].ToLowerInvariant()}");
        }
    }

    public static RouteGroupBuilder Prefix(string prefix) => new RouteGroupBuilder().Prefix(prefix);
    public static RouteGroupBuilder Middleware(params string[] middleware) => new RouteGroupBuilder().Middleware(middleware);
    public static RouteGroupBuilder Name(string namePrefix) => new RouteGroupBuilder().Name(namePrefix);

    public static void Group(string prefix, string[] middleware, Action routes) =>
        new RouteGroupBuilder().Prefix(prefix).Middleware(middleware).Group(routes);

    /// <summary>Register a route middleware alias, e.g. <c>Route.AliasMiddleware&lt;EnsureAdmin&gt;("admin")</c>.</summary>
    public static void AliasMiddleware<TMiddleware>(string name) where TMiddleware : IRouteMiddleware =>
        Registry.Aliases[name] = typeof(TMiddleware);

    static MethodInfo ActionOf<TController>(Func<TController, Delegate> action)
    {
        // Instance created without a constructor: the lambda only takes a method group and does not run anything.
        var probe = (TController)RuntimeHelpers.GetUninitializedObject(typeof(TController));
        return action(probe).Method;
    }
}

/// <summary>Per-route middleware (aliases "auth", "guest", or application-defined).</summary>
public interface IRouteMiddleware
{
    Task Handle(HttpContext context, Func<Task> next);
}

/// <summary>
/// Route middleware that takes parameters after its alias, like Laravel's <c>role:admin,editor</c>:
/// the text after the colon is split on commas and passed as <paramref name="parameters"/>.
/// Without parameters (<c>"role"</c>) it receives an empty array.
/// </summary>
public interface IParameterizedRouteMiddleware : IRouteMiddleware
{
    Task Handle(HttpContext context, Func<Task> next, string[] parameters);

    Task IRouteMiddleware.Handle(HttpContext context, Func<Task> next) => Handle(context, next, []);
}

public sealed class RouteDefinition
{
    public required string[] Methods { get; init; }
    public required string Pattern { get; init; }
    public required Type Controller { get; init; }
    public required MethodInfo Action { get; init; }
    public required string NamePrefix { get; init; }
    internal string? RouteName { get; private set; }
    internal List<string> MiddlewareNames { get; init; } = [];

    public RouteDefinition Name(string name) { RouteName = NamePrefix + name; return this; }
    public RouteDefinition Middleware(params string[] names) { MiddlewareNames.AddRange(names); return this; }
    internal List<CanMetadata> Abilities { get; } = [];

    /// <summary>
    /// Authorize with the Gate before the action runs, passing the named action parameters (after model binding):
    /// <c>.Can("update", "post")</c>. Unauthorized → 403.
    /// </summary>
    public RouteDefinition Can(string ability, params string[] parameters) { Abilities.Add(new(ability, parameters, null)); return this; }

    /// <summary>Authorize an ability that takes a model type, e.g. <c>.Can&lt;Post&gt;("create")</c> → PostPolicy.Create(user).</summary>
    public RouteDefinition Can<TModel>(string ability) { Abilities.Add(new(ability, [], typeof(TModel))); return this; }

    public override string ToString() =>
        $"{string.Join("|", Methods),-10} {Pattern,-30} {RouteName ?? "",-20} {Controller.Name}.{Action.Name}" +
        (MiddlewareNames.Count > 0 ? $"  [{string.Join(", ", MiddlewareNames)}]" : "") +
        string.Concat(Abilities.Select(a => $"  can:{a.Ability}"));
}

public sealed class RouteGroupBuilder
{
    string prefix = "", namePrefix = "";
    readonly List<string> middleware = [];

    public RouteGroupBuilder Prefix(string value)
    {
        if (value.Trim('/').Length > 0) prefix += "/" + value.Trim('/');
        return this;
    }
    public RouteGroupBuilder Middleware(params string[] names) { middleware.AddRange(names); return this; }
    public RouteGroupBuilder Name(string value) { namePrefix += value; return this; }

    public void Group(Action routes)
    {
        var registry = Facade.Resolve<RouteRegistry>();
        registry.Groups.Push((prefix, middleware.ToArray(), namePrefix));
        try { routes(); }
        finally { registry.Groups.Pop(); }
    }
}

/// <summary>The application's routes. Singleton; mapped to MVC endpoints after all providers Boot.</summary>
public sealed class RouteRegistry
{
    internal List<RouteDefinition> Routes { get; } = [];
    internal Stack<(string Prefix, string[] Middleware, string NamePrefix)> Groups { get; } = new();
    internal Dictionary<string, Type> Aliases { get; } = new()
    {
        ["auth"] = typeof(Authenticate),
        ["guest"] = typeof(RedirectIfAuthenticated),
        ["verified"] = typeof(EnsureEmailIsVerified),
        ["signed"] = typeof(ValidateSignature),
    };

    public IReadOnlyList<RouteDefinition> All => Routes;

    internal RouteDefinition Add(string[] methods, string pattern, Type controller, MethodInfo action)
    {
        var groups = Groups.Reverse().ToList();
        var full = string.Concat(groups.Select(g => g.Prefix)) + "/" + pattern.Trim('/');
        var route = new RouteDefinition
        {
            Methods = methods,
            Pattern = "/" + full.Trim('/'),
            Controller = controller,
            Action = action,
            NamePrefix = string.Concat(groups.Select(g => g.NamePrefix)),
            MiddlewareNames = groups.SelectMany(g => g.Middleware).ToList(),
        };
        Routes.Add(route);
        return route;
    }

    internal void Map(IEndpointRouteBuilder endpoints)
    {
        for (var i = 0; i < Routes.Count; i++)
        {
            var route = Routes[i];
            var middleware = ResolveMiddleware(route.MiddlewareNames, route.Pattern);

            var controller = route.Controller.Name.EndsWith("Controller") ? route.Controller.Name[..^"Controller".Length] : route.Controller.Name;
            var action = route.Action.GetCustomAttribute<ActionNameAttribute>()?.Name
                         ?? (route.Action.Name.EndsWith("Async") ? route.Action.Name[..^"Async".Length] : route.Action.Name);

            endpoints.MapControllerRoute(route.RouteName ?? $"__dotblaze_{i}", route.Pattern.TrimStart('/'), new { controller, action })
                .Add(b =>
                {
                    b.Metadata.Add(new HttpMethodMetadata(route.Methods));
                    if (middleware.Length > 0) b.Metadata.Add(new RouteMiddlewareMetadata(middleware));
                    foreach (var can in route.Abilities) b.Metadata.Add(can);
                });
        }
    }

    /// <summary>Turns <c>"name"</c> / <c>"name:a,b"</c> entries into middleware types and parameters; unknown aliases throw.</summary>
    internal RouteMiddlewareEntry[] ResolveMiddleware(IEnumerable<string> names, string pattern)
    {
        var entries = new List<RouteMiddlewareEntry>();
        foreach (var name in names)
        {
            var colon = name.IndexOf(':');
            var alias = (colon < 0 ? name : name[..colon]).Trim();
            var parameters = colon < 0 ? [] : name[(colon + 1)..].Split(',', StringSplitOptions.TrimEntries);
            if (!Aliases.TryGetValue(alias, out var type))
                throw new InvalidOperationException($"Unknown route middleware: {alias} ({pattern}).");
            if (parameters.Length > 0 && !typeof(IParameterizedRouteMiddleware).IsAssignableFrom(type))
                throw new InvalidOperationException(
                    $"Route middleware '{alias}' ({type.Name}) does not take parameters, but '{name}' passes some ({pattern}). Implement IParameterizedRouteMiddleware to accept them.");
            entries.Add(new(name.Trim(), alias, type, parameters));
        }
        return [.. entries];
    }
}

internal sealed record RouteMiddlewareEntry(string Name, string Alias, Type Type, string[] Parameters);

internal sealed record RouteMiddlewareMetadata(RouteMiddlewareEntry[] Middleware);

internal static class RouteMiddlewarePipeline
{
    public static Task Run(HttpContext context, Func<Task> next)
    {
        var metadata = context.GetEndpoint()?.Metadata.GetMetadata<RouteMiddlewareMetadata>();
        return metadata is null ? next() : Run(context, metadata.Middleware, next);
    }

    public static Task Run(HttpContext context, IEnumerable<RouteMiddlewareEntry> entries, Func<Task> next)
    {
        Func<Task> pipeline = next;
        foreach (var entry in entries.Reverse())
        {
            var inner = pipeline;
            var middleware = (IRouteMiddleware)ActivatorUtilities.CreateInstance(context.RequestServices, entry.Type);
            pipeline = middleware is IParameterizedRouteMiddleware parameterized
                ? () => parameterized.Handle(context, inner, entry.Parameters)
                : () => middleware.Handle(context, inner);
        }
        return pipeline();
    }
}
