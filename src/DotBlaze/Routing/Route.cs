using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace DotBlaze;

/// <summary>
/// Laravel-style route definitions to MVC controllers: <c>Route.Get&lt;PostController&gt;("/posts/{post}", c => c.Show)</c>.
/// Called from a provider (RouteServiceProvider) during Boot.
/// </summary>
public static partial class Route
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

    /// <summary>Name of the route that matched the current request (<c>Route::currentRouteName()</c>), or null when it has none.</summary>
    public static string? CurrentRouteName() => RouteNames.Current(Facade.Resolve<IHttpContextAccessor>().HttpContext);

    /// <summary>
    /// True if the current route's name matches any pattern, where <c>*</c> matches anything (<c>Route::is()</c>):
    /// <c>Route.Is("admin.*")</c>, <c>Route.Is("posts.index", "posts.show")</c>.
    /// </summary>
    public static bool Is(params string[] patterns) => RouteNames.Is(Facade.Resolve<IHttpContextAccessor>().HttpContext, patterns);

    public static RouteGroupBuilder Prefix(string prefix) => new RouteGroupBuilder().Prefix(prefix);
    public static RouteGroupBuilder Middleware(params string[] middleware) => new RouteGroupBuilder().Middleware(middleware);
    public static RouteGroupBuilder Name(string namePrefix) => new RouteGroupBuilder().Name(namePrefix);
    public static RouteGroupBuilder WithoutMiddleware(params string[] aliases) => new RouteGroupBuilder().WithoutMiddleware(aliases);

    public static void Group(string prefix, string[] middleware, Action routes) =>
        new RouteGroupBuilder().Prefix(prefix).Middleware(middleware).Group(routes);

    /// <summary>Register a route middleware alias, e.g. <c>Route.AliasMiddleware&lt;EnsureAdmin&gt;("admin")</c>.</summary>
    public static void AliasMiddleware<TMiddleware>(string name) where TMiddleware : IRouteMiddleware =>
        Registry.Aliases[name] = typeof(TMiddleware);

    /// <summary>
    /// Define (or replace) a middleware group, used like an alias: <c>.Middleware("admin-area")</c>.
    /// Built in: <c>web</c> (trim-strings, csrf), the default for every route, and <c>api</c> (trim-strings, csrf.api, throttle:api).
    /// </summary>
    public static void MiddlewareGroup(string name, params string[] middleware) => Registry.MiddlewareGroups[name] = [.. middleware];

    /// <summary>Add middleware to the end of a group, e.g. <c>Route.PushMiddlewareToGroup("web", "locale")</c>.</summary>
    public static void PushMiddlewareToGroup(string group, params string[] middleware) => Registry.Group(group).AddRange(middleware);

    /// <summary>Add middleware to the start of a group.</summary>
    public static void PrependMiddlewareToGroup(string group, params string[] middleware) => Registry.Group(group).InsertRange(0, middleware);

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
/// the text after the colon is split on commas and passed as <c>parameters</c>.
/// Without parameters (<c>"role"</c>) it receives an empty array.
/// </summary>
public interface IParameterizedRouteMiddleware : IRouteMiddleware
{
    Task Handle(HttpContext context, Func<Task> next, string[] parameters);

    Task IRouteMiddleware.Handle(HttpContext context, Func<Task> next) => Handle(context, next, []);
}

public sealed partial class RouteDefinition
{
    public required string[] Methods { get; init; }
    public required string Pattern { get; init; }
    public required Type Controller { get; init; }
    public required MethodInfo Action { get; init; }
    public required string NamePrefix { get; init; }
    internal string? RouteName { get; private set; }
    internal List<string> MiddlewareNames { get; init; } = [];
    internal List<string> ExcludedMiddleware { get; init; } = [];

    /// <summary>Every route is in the <c>web</c> group unless it is in <c>web</c> or <c>api</c> explicitly.</summary>
    internal List<string> EffectiveMiddlewareNames =>
        MiddlewareNames.Contains("web") || MiddlewareNames.Contains("api") ? MiddlewareNames : ["web", .. MiddlewareNames];

    public RouteDefinition Name(string name) { RouteName = NamePrefix + name; return this; }
    public RouteDefinition Middleware(params string[] names) { MiddlewareNames.AddRange(names); return this; }

    /// <summary>Leave out middleware this route would get from its groups, by alias: <c>.WithoutMiddleware("csrf")</c>.</summary>
    public RouteDefinition WithoutMiddleware(params string[] aliases) { ExcludedMiddleware.AddRange(aliases); return this; }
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
        $"  [{string.Join(", ", EffectiveMiddlewareNames)}]" +
        (ExcludedMiddleware.Count > 0 ? $" without [{string.Join(", ", ExcludedMiddleware)}]" : "") +
        string.Concat(Abilities.Select(a => $"  can:{a.Ability}")) +
        (Version == null ? "" : $"  v{Version.Number}") +
        (Version?.Sunset is { } sunset ? $"  sunset={sunset:R}" : "") +
        (Version?.Successor is { } successor ? $"  successor={successor}" : "");
}

public sealed class RouteGroupBuilder
{
    string prefix = "", namePrefix = "";
    readonly List<string> middleware = [], without = [];

    public RouteGroupBuilder Prefix(string value)
    {
        if (value.Trim('/').Length > 0) prefix += "/" + value.Trim('/');
        return this;
    }
    public RouteGroupBuilder Middleware(params string[] names) { middleware.AddRange(names); return this; }
    public RouteGroupBuilder Name(string value) { namePrefix += value; return this; }
    /// <summary>Leave out middleware the group's routes would get, by alias: <c>Route.WithoutMiddleware("csrf").Group(...)</c>.</summary>
    public RouteGroupBuilder WithoutMiddleware(params string[] aliases) { without.AddRange(aliases); return this; }

    public void Group(Action routes)
    {
        var registry = Facade.Resolve<RouteRegistry>();
        registry.Groups.Push((prefix, middleware.ToArray(), namePrefix, without.ToArray()));
        try { routes(); }
        finally { registry.Groups.Pop(); }
    }
}

/// <summary>The application's routes. Singleton; mapped to MVC endpoints after all providers Boot.</summary>
internal sealed class RouteRegistry
{
    internal List<RouteDefinition> Routes { get; } = [];
    internal Stack<(string Prefix, string[] Middleware, string NamePrefix, string[] Without)> Groups { get; } = new();
    internal Dictionary<string, Type> Aliases { get; } = new()
    {
        ["auth"] = typeof(Authenticate),
        ["guest"] = typeof(RedirectIfAuthenticated),
        ["verified"] = typeof(EnsureEmailIsVerified),
        ["signed"] = typeof(ValidateSignature),
        ["csrf"] = typeof(ValidateCsrfToken),
        ["csrf.api"] = typeof(ValidateApiCsrfToken),
        ["trim-strings"] = typeof(TrimStrings),
        ["throttle"] = typeof(ThrottleRequests),
        ["cache.headers"] = typeof(SetCacheHeaders),
        ["password.confirm"] = typeof(RequirePassword),
        ["abilities"] = typeof(CheckAbilities),
        ["ability"] = typeof(CheckForAnyAbility),
        ["precognitive"] = typeof(HandlePrecognitiveRequests),
    };
    internal Dictionary<string, List<string>> MiddlewareGroups { get; } = new()
    {
        ["web"] = ["trim-strings", "csrf"],
        ["api"] = ["trim-strings", "csrf.api", "throttle:api"],
    };

    internal List<string> Group(string name) =>
        MiddlewareGroups.TryGetValue(name, out var group) ? group : throw new InvalidOperationException($"Unknown middleware group: {name}.");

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
            ExcludedMiddleware = groups.SelectMany(g => g.Without).ToList(),
        };
        Routes.Add(route);
        return route;
    }

    internal void Map(IEndpointRouteBuilder endpoints)
    {
        var ordered = Routes.OrderBy(r => r.IsFallback).ThenByDescending(r => r.IsFallback ? r.Pattern.Length : 0).ToArray();
        for (var i = 0; i < ordered.Length; i++)
        {
            var route = ordered[i];
            var middleware = ResolveMiddleware(route.EffectiveMiddlewareNames, route.Pattern, route.ExcludedMiddleware);

            var controller = route.Controller.Name.EndsWith("Controller") ? route.Controller.Name[..^"Controller".Length] : route.Controller.Name;
            var action = route.Action.GetCustomAttribute<ActionNameAttribute>()?.Name
                         ?? (route.Action.Name.EndsWith("Async") ? route.Action.Name[..^"Async".Length] : route.Action.Name);

            var defaults = new RouteValueDictionary { ["controller"] = controller, ["action"] = action, [ControllerTypeConvention.Key] = route.Controller.FullName };
            endpoints.MapControllerRoute(route.RouteName ?? $"__dotblaze_{i}", route.MatchPattern.TrimStart('/'), defaults)
                .Add(b =>
                {
                    b.Metadata.Add(route);
                    b.Metadata.Add(new HttpMethodMetadata(route.Methods));
                    if (middleware.Length > 0) b.Metadata.Add(new RouteMiddlewareMetadata(middleware));
                    if (route.RouteName is { } name) b.Metadata.Add(new RouteNameIs(name));
                    foreach (var can in route.Abilities) b.Metadata.Add(can);
                });
        }
    }

    /// <summary>
    /// Turns <c>"name"</c> / <c>"name:a,b"</c> entries into middleware types and parameters, expanding groups;
    /// <paramref name="without"/> aliases are left out, and repeated entries run once. Unknown aliases throw.
    /// </summary>
    internal RouteMiddlewareEntry[] ResolveMiddleware(IEnumerable<string> names, string pattern, IEnumerable<string>? without = null)
    {
        var excluded = new HashSet<string>(without ?? [], StringComparer.Ordinal);
        var entries = new List<RouteMiddlewareEntry>();
        Expand(names, []);
        return [.. entries.DistinctBy(e => e.Name).Where(e => !excluded.Contains(e.Alias))];

        void Expand(IEnumerable<string> list, HashSet<string> expanding)
        {
            foreach (var raw in list)
            {
                var name = raw.Trim();
                var colon = name.IndexOf(':');
                var alias = (colon < 0 ? name : name[..colon]).Trim();
                var parameters = colon < 0 ? [] : name[(colon + 1)..].Split(',', StringSplitOptions.TrimEntries);
                if (colon < 0 && MiddlewareGroups.TryGetValue(alias, out var group))
                {
                    if (!expanding.Add(alias)) throw new InvalidOperationException($"Middleware group '{alias}' contains itself ({pattern}).");
                    Expand(group, expanding);
                    expanding.Remove(alias);
                    continue;
                }
                if (!Aliases.TryGetValue(alias, out var type))
                    throw new InvalidOperationException($"Unknown route middleware: {alias} ({pattern}).");
                if (parameters.Length > 0 && !typeof(IParameterizedRouteMiddleware).IsAssignableFrom(type))
                    throw new InvalidOperationException(
                        $"Route middleware '{alias}' ({type.Name}) does not take parameters, but '{name}' passes some ({pattern}). Implement IParameterizedRouteMiddleware to accept them.");
                entries.Add(new(name, alias, type, parameters));
            }
        }
    }
}

/// <summary>
/// Gives every controller action a route value with the controller's full type name, so a route maps to exactly its
/// controller even when two controllers share a name (<c>PostController</c> and <c>Api.PostController</c>).
/// </summary>
internal sealed class ControllerTypeConvention : Microsoft.AspNetCore.Mvc.ApplicationModels.IControllerModelConvention
{
    public const string Key = "dotblaze_controller";

    public void Apply(Microsoft.AspNetCore.Mvc.ApplicationModels.ControllerModel controller) =>
        controller.RouteValues[Key] = controller.ControllerType.FullName;
}

internal sealed record RouteMiddlewareEntry(string Name, string Alias, Type Type, string[] Parameters);

internal sealed record RouteMiddlewareMetadata(RouteMiddlewareEntry[] Middleware);

/// <summary>The name given with <c>.Name(...)</c>, so a request can ask which named route matched it.</summary>
internal sealed record RouteNameIs(string Name);

/// <summary>Laravel's <c>routeIs</c>: matches the current route name against patterns where <c>*</c> matches any characters.</summary>
internal static class RouteNames
{
    public static string? Current(HttpContext? context) => context?.GetEndpoint()?.Metadata.GetMetadata<RouteNameIs>()?.Name;

    public static bool Is(HttpContext? context, string[] patterns) =>
        Current(context) is { } name && patterns.Any(pattern => Matches(pattern, name));

    /// <summary>Case-sensitive like Laravel's <c>Str::is</c>; <c>*</c> also matches dots, so "admin.*" matches "admin.users.edit".</summary>
    internal static bool Matches(string pattern, string name)
    {
        if (!pattern.Contains('*')) return pattern == name;
        var parts = pattern.Split('*');
        if (!name.StartsWith(parts[0], StringComparison.Ordinal)) return false;
        var position = parts[0].Length;
        for (var i = 1; i < parts.Length - 1; i++)
        {
            var found = name.IndexOf(parts[i], position, StringComparison.Ordinal);
            if (found < 0) return false;
            position = found + parts[i].Length;
        }
        return name.Length - position >= parts[^1].Length && name.EndsWith(parts[^1], StringComparison.Ordinal);
    }
}

internal static class RouteMiddlewarePipeline
{
    public static Task Run(HttpContext context, Func<Task> next)
    {
        var endpoint = context.GetEndpoint();
        if (endpoint?.Metadata.GetMetadata<RouteDefinition>()?.Version is { } version)
        {
            if (version.Sunset is { } sunset) context.Response.Headers["Sunset"] = sunset.ToString("R");
            if (version.Successor is { } successor)
                context.Response.Headers.Append("Link", $"<{successor}>; rel=\"successor-version\"");
        }
        var metadata = endpoint?.Metadata.GetMetadata<RouteMiddlewareMetadata>();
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
