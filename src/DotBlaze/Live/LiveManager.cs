using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Routing;

namespace DotBlaze;

/// <summary>Render live components in a view: <c>@await Live.Render&lt;Counter&gt;()</c>, and add <c>@Live.Scripts()</c> to the layout.</summary>
public static class Live
{
    static LiveManager Manager => Facade.Resolve<LiveManager>();

    /// <summary>
    /// Render a component. <paramref name="parameters"/> set its public properties before Mount().
    /// <paramref name="key"/> identifies a child inside another live component across re-renders (default: its position).
    /// <paramref name="lazy"/>: render <see cref="LiveComponent.Placeholder"/> first and load when it enters the viewport.
    /// <paramref name="model"/>: bind the child's [Modelable] property to this property path in its parent.
    /// </summary>
    public static Task<IHtmlContent> Render<T>(object? parameters = null, string? key = null, bool lazy = false, string? model = null) where T : LiveComponent =>
        Manager.RenderTag(typeof(T), parameters, key, lazy, model);

    /// <summary>Render a component by name, e.g. "contact-form".</summary>
    public static Task<IHtmlContent> Render(string name, object? parameters = null, string? key = null, bool lazy = false, string? model = null) =>
        Manager.RenderTag(Manager.Registry.TypeOf(name) ?? throw new InvalidOperationException($"Unknown live component '{name}'."), parameters, key, lazy, model);

    /// <summary>
    /// Middleware aliases that are not run again on live updates. Every other middleware of the page's route is
    /// (persistent middleware); <c>guest</c>, <c>signed</c>, <c>csrf</c>, and <c>trim-strings</c> are skipped by default.
    /// </summary>
    public static void SkipPersistentMiddleware(params string[] aliases) => Manager.Registry.NonPersistent.UnionWith(aliases);

    /// <summary>The CSRF token, styles, and standalone Live runtime for the layout's &lt;head&gt;.</summary>
    public static IHtmlContent Scripts() => Manager.Scripts();
    public static IHtmlContent Scripts(bool csp = false, bool esm = false) => Manager.Scripts(csp, esm);
}

/// <summary>Live component types in the application assembly, by name.</summary>
internal sealed class LiveRegistry
{
    readonly Dictionary<string, Type> byName;

    public LiveRegistry(AppAssembly app)
    {
        byName = new(StringComparer.Ordinal);
        foreach (var type in app.Types(typeof(LiveComponent)).Where(t => !t.ContainsGenericParameters))
            if (!byName.TryAdd(NameOf(type), type))
                throw new InvalidOperationException($"Two live components are named '{NameOf(type)}': {byName[NameOf(type)].FullName} and {type.FullName}.");
    }

    public Type? TypeOf(string name) => byName.GetValueOrDefault(name);

    /// <summary>Route middleware aliases not run again on live updates.</summary>
    public HashSet<string> NonPersistent { get; } = new(StringComparer.Ordinal) { "guest", "signed", "csrf", "trim-strings" };

    public static string NameOf(Type type) => type.GetCustomAttribute<LiveNameAttribute>()?.Name ?? Naming.Snake(type.Name).Replace('_', '-');
}

/// <summary>Reflection data per component type: state properties, callable actions, hooks, and listeners.</summary>
internal sealed class LiveType
{
    static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, LiveType> cache = new();
    public static LiveType Of(Type type) => cache.GetOrAdd(type, t => new LiveType(t));

    static readonly HashSet<string> Reserved = ["Mount", "Boot", "Hydrate", "Dehydrate", "Updating", "Updated", "Rendering", "Render", "Placeholder", "Rules", "Validate", "ValidateOnly",
        "Error", "HasError", "HasErrors", "AddError", "ResetErrors", "Dispatch", "DispatchTo", "DispatchSelf", "Redirect", "RedirectRoute", "Flash", "SkipRender", "Computed", "ForgetComputed", "Download", "Stream"];

    public PropertyInfo[] Properties { get; }
    public Dictionary<string, MethodInfo> Actions { get; }
    public Dictionary<string, MethodInfo[]> Listeners { get; }
    public PropertyInfo? Modelable { get; }

    LiveType(Type type)
    {
        Properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetMethod is { IsPublic: true } && p.SetMethod is { IsPublic: true } && p.GetIndexParameters().Length == 0 && !IsBase(p.DeclaringType!))
            .ToArray();
        var modelable = Properties.Where(p => p.IsDefined(typeof(ModelableAttribute))).ToArray();
        if (modelable.Length > 1) throw new InvalidOperationException($"{type.Name} may have only one [Modelable] property.");
        Modelable = modelable.SingleOrDefault();
        if (Modelable is not null && (IsLocked(Modelable) || Modelable.IsDefined(typeof(ReactiveAttribute))))
            throw new InvalidOperationException("A [Modelable] property must be writable.");
        foreach (var p in Properties.Where(p => p.IsDefined(typeof(UrlAttribute))))
        {
            if (IsLocked(p) || p.IsDefined(typeof(ReactiveAttribute)))
                throw new InvalidOperationException($"URL property {p.Name} must be writable.");
            var valueType = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
            if (valueType != typeof(string) && valueType != typeof(bool) && (valueType.IsEnum || Type.GetTypeCode(valueType) is < TypeCode.SByte or > TypeCode.Decimal))
                throw new InvalidOperationException($"URL property {p.Name} must be a string, boolean, or number.");
        }
        if (Properties.Where(p => p.IsDefined(typeof(UrlAttribute))).GroupBy(p => p.GetCustomAttribute<UrlAttribute>()!.Name ?? p.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
            throw new InvalidOperationException($"{type.Name} has duplicate URL parameter names.");
        var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => !m.IsSpecialName && !m.IsGenericMethod && !IsBase(m.GetBaseDefinition().DeclaringType!) && !Reserved.Contains(m.Name)
                        && !m.Name.StartsWith("Updating") && !m.Name.StartsWith("Updated")
                        && m.GetParameters().All(p => !p.ParameterType.IsByRef))
            .ToList();
        Actions = methods.GroupBy(m => m.Name).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        Listeners = methods.SelectMany(m => m.GetCustomAttributes<OnAttribute>().Select(a => (a.Event, m)))
            .GroupBy(x => x.Event).ToDictionary(g => g.Key, g => g.Select(x => x.m).ToArray());
    }

    static bool IsBase(Type t) => t == typeof(object) || t == typeof(LiveComponent) || t.IsGenericType && t.GetGenericTypeDefinition() == typeof(LiveComponent<>);

    public PropertyInfo? Property(string name) => Properties.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    public static bool IsLocked(PropertyInfo p) => p.IsDefined(typeof(LockedAttribute))
        || ModelJson.IsModel(p.PropertyType)
        || p.PropertyType.IsGenericType && p.PropertyType.GetGenericArguments().Any(ModelJson.IsModel);
}

/// <summary>The request the browser sends to /_live/update.</summary>
internal sealed record LiveRequest(string Snapshot, string Checksum, Dictionary<string, JsonElement>? Updates, List<LiveCall>? Calls, string? Parent = null, LiveIslandTarget? Island = null);
internal sealed record LiveCall(string Method, List<JsonElement>? Params);
internal sealed record LiveParentUpdate(string Id, Dictionary<string, JsonElement> Values);
internal sealed record LiveBatchRequest(LiveRequest[] Components);

internal sealed partial class LiveManager(IServiceProvider services, LiveRegistry registry, RouteRegistry routes, IDataProtectionProvider protection, IViewRenderer views, IHttpContextAccessor accessor, LiveRouteMatcher? matcher = null)
{
    public LiveRegistry Registry => registry;
    readonly IDataProtector signer = protection.CreateProtector("DotBlaze.Live.Snapshot");
    readonly IDataProtector parentSigner = protection.CreateProtector("DotBlaze.Live.Parent");

    // Children rendered by the component that is currently rendering (an update re-render keeps existing children).
    static readonly AsyncLocal<RenderScope?> scope = new();
    sealed class RenderScope(LiveComponent component)
    {
        public LiveComponent Component { get; } = component;
        public Dictionary<string, LiveChild> Previous { get; } = component.State.Children;
        public Dictionary<string, LiveChild> Children { get; } = new(component.State.Children);
        public string? Island;
        public int Position;
    }

    internal static async Task<string> RenderIslandBody(string id, Func<Task<string>> render)
    {
        var current = scope.Value ?? throw new InvalidOperationException("An island needs a Live render scope.");
        var (island, position) = (current.Island, current.Position);
        current.Island = id;
        current.Position = 0;
        foreach (var key in current.Children.Where(c => c.Value.Island == id).Select(c => c.Key).ToArray())
            current.Children.Remove(key);
        try { return await render(); }
        finally { (current.Island, current.Position) = (island, position); }
    }

    // ---- first render ----

    public async Task<IHtmlContent> RenderTag(Type type, object? parameters, string? key, bool lazy, string? model = null)
    {
        var parent = scope.Value;
        var metadata = LiveType.Of(type);
        var values = new Dictionary<string, object?>(Naming.ToDictionary(parameters), StringComparer.OrdinalIgnoreCase);
        LiveModelBinding? binding = null;
        if (model is not null)
        {
            if (parent is null || metadata.Modelable is null) throw new InvalidOperationException("live:model on a child needs a parent and a [Modelable] property.");
            binding = new(parent.Component.Id, model, metadata.Modelable.Name);
            values[metadata.Modelable.Name] = LiveBinding.Read(parent.Component, model);
        }
        key ??= parent is null ? null : "p" + parent.Position++;
        if (parent?.Island is { } island) key = island + ":" + key;
        if (parent is not null && key is not null && parent.Previous.TryGetValue(key, out var existing))
        {
            // Already on the page: the browser keeps it (and its state) when the parent is patched.
            parent.Children[key] = existing;
            var props = new Dictionary<string, object?>();
            foreach (var (name, value) in values)
            {
                var prop = metadata.Property(name) ?? throw new ArgumentException($"{type.Name} has no public property '{name}'.");
                if (prop.IsDefined(typeof(ReactiveAttribute)) || binding?.ChildProperty == prop.Name)
                    props[prop.Name] = Values.To(value, prop.PropertyType);
            }
            var attributes = "";
            if (props.Count > 0)
            {
                var json = JsonSerializer.Serialize(new { Id = existing.Id, Values = props }, LiveJson.Options);
                attributes = $" live:props=\"{WebUtility.HtmlEncode(JsonSerializer.Serialize(new { values = props, token = parentSigner.Protect(json) }, LiveJson.Options))}\"";
            }
            return new HtmlString($"<{existing.Tag} live:id=\"{existing.Id}\"{attributes}></{existing.Tag}>");
        }

        var component = Create(type);
        component.State.Id = Str.Random(20);
        component.State.Route = RouteInfo();
        component.State.Model = binding;
        foreach (var (name, value) in values)
        {
            var prop = LiveType.Of(type).Property(name) ?? throw new ArgumentException($"{type.Name} has no public property '{name}'.");
            prop.SetValue(component, Values.To(value, prop.PropertyType));
        }

        await component.Boot();
        foreach (var extension in Extensions(component)) await extension.Boot(component);
        foreach (var prop in metadata.Properties)
        {
            if (prop.GetCustomAttribute<UrlAttribute>() is not { } url) continue;
            component.State.UrlDefaults[prop.Name] = JsonSerializer.SerializeToNode(prop.GetValue(component), prop.PropertyType, LiveJson.Options);
            if (accessor.HttpContext?.Request.Query.TryGetValue(url.Name ?? prop.Name, out var query) == true)
            {
                try { prop.SetValue(component, Values.To(query.ToString(), prop.PropertyType)); }
                catch (Exception e) when (e is FormatException or ArgumentException or InvalidCastException or OverflowException)
                { throw new LiveException($"Invalid URL value for {prop.Name}."); }
            }
        }
        string html;
        if (lazy)
        {
            component.State.Lazy = true;
            html = component.Placeholder();
        }
        else
        {
            await component.Mount();
            await component.Rendering();
            html = await RenderView(component);
        }
        await component.Dehydrate();
        var result = WithRootAttributes(component, html, out var tag);
        if (parent is not null && key is not null) parent.Children[key] = new LiveChild(component.Id, tag, parent.Island);
        return new HtmlString(result);
    }

    // ---- updates ----

    public async Task<IResult> Update(LiveRequest request, Func<LiveStreamFrame, Task>? stream = null)
    {
        accessor.HttpContext!.Items.Remove(RouteKey);
        if (string.IsNullOrEmpty(request.Snapshot) || string.IsNullOrEmpty(request.Checksum))
            throw new LiveException("Missing component snapshot.");
        var root = Verify(request.Snapshot, request.Checksum);
        var route = root["memo"]?["route"] as JsonObject;
        if (route is not null && await CheckRoute(route) is { } refused) return refused;
        // Children rendered by this update keep the page's route, never /_live/update's.
        accessor.HttpContext!.Items[RouteKey] = route;

        var (component, type) = Restore(root);
        if (request.Island is { } island) LiveIslandRenderer.Validate(component.State, island);
        component.State.IslandTarget = request.Island;
        component.State.Stream = stream ?? (frame => { component.State.Streams.Add(frame); return Task.CompletedTask; });
        await component.Boot();
        await component.Hydrate();
        foreach (var extension in Extensions(component)) await extension.Boot(component);

        try
        {
            if (request.Parent is not null)
            {
                LiveParentUpdate update;
                try { update = JsonSerializer.Deserialize<LiveParentUpdate>(parentSigner.Unprotect(request.Parent), LiveJson.Options)!; }
                catch (Exception e) when (e is CryptographicException or JsonException) { throw new LiveException("Invalid parent update.", 403); }
                if (update is null || update.Id != component.Id) throw new LiveException("Invalid parent update.", 403);
                foreach (var (name, value) in update.Values)
                {
                    var prop = type.Property(name);
                    if (prop is null || !prop.IsDefined(typeof(ReactiveAttribute)) && !prop.IsDefined(typeof(ModelableAttribute)))
                        throw new LiveException("Invalid parent property.", 403);
                    await ApplyUpdate(component, name, value, fromParent: true);
                }
            }
            foreach (var (name, value) in request.Updates ?? [])
                await ApplyUpdate(component, name, value);

            foreach (var call in request.Calls ?? [])
                await Call(component, type, call);
        }
        catch (LiveValidationException) { }   // errors are on the component; render them

        string? html = null;
        if (!component.State.SkipRender)
        {
            await component.Rendering();
            html = await RenderView(component);
        }
        await component.Dehydrate();
        component.State.TempData?.Save();

        var (snapshot, checksum) = Snapshot(component);
        return Results.Json(new
        {
            html = html is null || request.Island is not null ? null : WithRootAttributes(component, html, out _, includeSnapshot: false),
            snapshot,
            checksum,
            effects = new
            {
                islands = component.State.IslandRenderer?.Patches,
                download = component.State.Download,
                streams = component.State.Streams,
                redirect = component.State.Redirect,
                dispatches = component.State.Dispatches.Select(d => new { name = d.Name, data = d.Data, to = d.To }),
            },
        });
    }

    // ---- persistent middleware ----

    const string RouteKey = "dotblaze.live.route";

    /// <summary>
    /// The page a component is rendered on, which every update checks again: its path, method and route, and the
    /// route's passed <c>.Can(...)</c> checks. Null outside a routed request (mail, queue jobs).
    /// </summary>
    internal JsonObject? RouteInfo()
    {
        var http = accessor.HttpContext;
        if (http is null) return null;
        if (http.Items.TryGetValue(RouteKey, out var cached)) return (JsonObject?)cached;

        JsonObject? info = null;
        if (http.GetEndpoint() is RouteEndpoint endpoint)
        {
            var can = http.Items[PassedCan.ItemsKey] as List<PassedCan> ?? [];
            info = new JsonObject
            {
                ["path"] = http.Request.Path.Value,
                ["method"] = http.Request.Method,
                ["query"] = http.Request.QueryString.Value,
                ["route"] = LiveRouteMatcher.Identity(endpoint),
                ["can"] = new JsonArray([.. can.Select(c => (JsonNode)new JsonObject
                {
                    ["ability"] = c.Ability,
                    ["args"] = new JsonArray([.. c.Arguments.Select(SerializeArgument)]),
                })]),
            };
        }
        http.Items[RouteKey] = info;
        return info;
    }

    /// <summary>
    /// Refused because the page's path no longer resolves to the route the component was rendered on (the routes
    /// changed, or the snapshot comes from elsewhere). Like a stale page: the browser offers to reload.
    /// </summary>
    static IResult RouteChanged() =>
        Results.Json(new { message = "This page has expired.", expired = true }, statusCode: StatusCodes.Status404NotFound);

    /// <summary>Runs the stored middleware as if the page were requested again, then the Can checks. Null when allowed.</summary>
    /// <summary>Uploads belong to a component: verify its snapshot and run its page's checks. Null when allowed.</summary>
    internal async Task<IResult?> AuthorizeUpload(string? snapshot, string? checksum)
    {
        if (string.IsNullOrEmpty(snapshot) || string.IsNullOrEmpty(checksum))
            return Results.Json(new { message = "Uploads need the component's snapshot." }, statusCode: StatusCodes.Status400BadRequest);
        JsonNode root;
        try { root = Verify(snapshot, checksum); }
        catch (LiveException e) { return Results.Json(new { message = e.Message }, statusCode: e.Status); }
        return root["memo"]?["route"] is JsonObject route ? await CheckRoute(route) : null;
    }

    internal async Task<IResult?> CheckRoute(JsonObject route)
    {
        var http = accessor.HttpContext!;
        var path = route["path"]?.GetValue<string>() ?? "/";

        // Match the page's path again, like the router would: it must still resolve to the same route, and that
        // route's middleware as defined now is what runs. Snapshots from before route identities were stored
        // (no "route") skip the match, but still run the middleware they stored.
        var storedRoute = route["route"]?.GetValue<string>();
        RouteMiddlewareEntry[] current = [];
        RouteValueDictionary? matchedValues = null;
        if (storedRoute is not null)
        {
            var match = (matcher ?? services.GetRequiredService<LiveRouteMatcher>()).Match(http, path, route["method"]?.GetValue<string>() ?? HttpMethods.Get);
            if (match is not { } found || LiveRouteMatcher.Identity(found.Endpoint) != storedRoute) return RouteChanged();
            matchedValues = found.Values;
            current = found.Endpoint.Metadata.GetMetadata<RouteMiddlewareMetadata>()?.Middleware
                .Where(m => !registry.NonPersistent.Contains(m.Alias)).ToArray() ?? [];
        }
        var stored = route["middleware"].Deserialize<string[]>() ?? [];
        var entries = (stored.Length > 0 ? routes.ResolveMiddleware(stored, path) : []).Concat(current).DistinctBy(e => e.Name).ToArray();
        if (entries.Length > 0)
        {
            var request = http.Request;
            var (method, requestPath, query, accept, requestedWith, values) =
                (request.Method, request.Path, request.QueryString, request.Headers.Accept, request.Headers.XRequestedWith, request.RouteValues);
            var body = http.Response.Body;
            using var buffer = new MemoryStream();
            var reached = false;
            try
            {
                // The middleware sees the page request (GET, its path and route values, wanting HTML), so e.g. "auth"
                // remembers the page as the intended URL and redirects to the login page.
                request.Method = HttpMethods.Get;
                request.Path = path;
                request.QueryString = new QueryString(route["query"]?.GetValue<string>() is { Length: > 0 } q ? q : null);
                request.Headers.Accept = "text/html";
                request.Headers.Remove("X-Requested-With");
                request.RouteValues = matchedValues ?? new RouteValueDictionary(route["values"].Deserialize<Dictionary<string, string?>>() ?? []);
                http.Response.Body = buffer;
                await RouteMiddlewarePipeline.Run(http, entries, () => { reached = true; return Task.CompletedTask; });
            }
            finally
            {
                (request.Method, request.Path, request.QueryString, request.RouteValues) = (method, requestPath, query, values);
                request.Headers.Accept = accept;
                if (requestedWith.Count > 0) request.Headers.XRequestedWith = requestedWith;
                http.Response.Body = body;
            }

            if (!reached)
            {
                var status = http.Response.StatusCode;
                var location = http.Response.Headers.Location.ToString();
                if (status is >= 300 and < 400 && location.Length > 0)
                {
                    http.Response.Headers.Remove("Location");
                    return Results.Json(new { effects = new { redirect = location } }, statusCode: StatusCodes.Status200OK);
                }
                return Results.Content(Encoding.UTF8.GetString(buffer.ToArray()), http.Response.ContentType,
                    statusCode: status == StatusCodes.Status200OK ? StatusCodes.Status403Forbidden : status);
            }
        }

        foreach (var can in route["can"]?.AsArray() ?? [])
        {
            var args = can!["args"]!.AsArray().Select(DeserializeArgument).ToArray();
            if (!await Gate.Allows(can["ability"]!.GetValue<string>(), args))
                return Results.Json(new { message = "This action is unauthorized." }, statusCode: StatusCodes.Status403Forbidden);
        }
        return null;
    }

    static JsonNode SerializeArgument(object? argument) => argument switch
    {
        null => new JsonObject { ["null"] = true },
        Type type => new JsonObject { ["class"] = TypeName(type) },
        _ => new JsonObject { ["type"] = TypeName(argument.GetType()), ["value"] = JsonSerializer.SerializeToNode(argument, argument.GetType(), LiveJson.Options) },
    };

    static object? DeserializeArgument(JsonNode? node)
    {
        if (node?["class"] is { } type) return Type.GetType(type.GetValue<string>(), throwOnError: true);
        if (node?["type"] is { } valueType) return node["value"].Deserialize(Type.GetType(valueType.GetValue<string>(), throwOnError: true)!, LiveJson.Options);
        return null;
    }

    static string TypeName(Type type) => $"{type.FullName}, {type.Assembly.GetName().Name}";

    async Task ApplyUpdate(LiveComponent component, string name, JsonElement value, bool fromParent = false)
    {
        PropertyInfo prop;
        object? parsed;
        try
        {
            (prop, parsed) = LiveBinding.Parse(component, name, value, fromParent);
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException)
        {
            component.ResetErrors(name);
            component.AddError(name, $"The {Naming.Snake(name).Replace('_', ' ')} field is invalid.");
            return;
        }

        var changed = name.Contains('.') ? name : prop.Name;
        foreach (var extension in Extensions(component)) await extension.Updating(component, changed, parsed);
        await component.Updating(changed, parsed);
        await InvokeHook(component, "Updating" + prop.Name, parsed);
        prop.SetValue(component, parsed);
        foreach (var extension in Extensions(component)) await extension.Updated(component, changed);
        await component.Updated(changed);
        await InvokeHook(component, "Updated" + prop.Name, parsed);
    }

    static async Task InvokeHook(LiveComponent component, string name, object? value)
    {
        var method = component.GetType().GetMethod(name, BindingFlags.Public | BindingFlags.Instance);
        if (method is null) return;
        var result = method.Invoke(component, method.GetParameters().Length == 1 ? [value] : []);
        if (result is Task task) await task;
    }

    static IEnumerable<ILiveExtension> Extensions(LiveComponent component) =>
        component is ILiveExtensionHost host ? host.LiveExtensions : [];

    async Task Call(LiveComponent component, LiveType type, LiveCall call)
    {
        switch (call.Method)
        {
            case "$refresh": return;
            case "__lazyLoad":
                if (!component.State.Lazy) return;
                component.State.Lazy = false;
                await component.Mount();
                return;
            case "__dispatch":
                var name = call.Params is [{ ValueKind: JsonValueKind.String } n, ..] ? n.GetString()! : throw new LiveException("Missing event name.");
                foreach (var listener in type.Listeners.GetValueOrDefault(name) ?? [])
                    await Invoke(component, listener, call.Params.Count > 1 ? [call.Params[1]] : []);
                return;
        }

        foreach (var extension in Extensions(component))
            if (await extension.Call(component, call.Method, call.Params ?? [])) return;

        if (!type.Actions.TryGetValue(call.Method, out var method))
            throw new LiveException($"{component.GetType().Name} has no public action '{call.Method}'.", StatusCodes.Status404NotFound);
        await Invoke(component, method, call.Params ?? []);
    }

    static async Task Invoke(LiveComponent component, MethodInfo method, List<JsonElement> args)
    {
        var parameters = method.GetParameters();
        var values = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            if (i < args.Count)
            {
                try { values[i] = args[i].Deserialize(parameters[i].ParameterType, LiveJson.Options); }
                catch (JsonException) { throw new LiveException($"Invalid argument '{parameters[i].Name}' for {method.Name}."); }
            }
            else if (parameters[i].HasDefaultValue) values[i] = parameters[i].DefaultValue;
            else throw new LiveException($"{method.Name} needs the argument '{parameters[i].Name}'.");
        }
        var result = method.Invoke(component, values);
        if (result is Task task) await task;
    }

    // ---- snapshot ----

    LiveComponent Create(Type type) => (LiveComponent)ActivatorUtilities.CreateInstance(ServiceScope.Current, type);

    (string Snapshot, string Checksum) Snapshot(LiveComponent component)
    {
        var type = LiveType.Of(component.GetType());
        var data = new JsonObject();
        foreach (var prop in type.Properties)
            data[prop.Name] = JsonSerializer.SerializeToNode(prop.GetValue(component), prop.PropertyType, LiveJson.Options);

        var memo = new JsonObject
        {
            ["id"] = component.Id,
            ["name"] = component.Name,
            ["errors"] = JsonSerializer.SerializeToNode(component.State.Errors),
            ["children"] = JsonSerializer.SerializeToNode(component.State.Children),
            ["islands"] = JsonSerializer.SerializeToNode(component.State.Islands),
            ["listeners"] = JsonSerializer.SerializeToNode(type.Listeners.Keys.ToArray()),
            ["lazy"] = component.State.Lazy,
            ["url"] = JsonSerializer.SerializeToNode(type.Properties.Where(p => p.IsDefined(typeof(UrlAttribute))).ToDictionary(p => p.Name, p => new
            {
                name = p.GetCustomAttribute<UrlAttribute>()!.Name ?? p.Name,
                history = p.GetCustomAttribute<UrlAttribute>()!.History,
                defaultValue = component.State.UrlDefaults[p.Name],
                type = (Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType) == typeof(bool) ? "boolean" : p.PropertyType == typeof(string) ? "string" : "number",
            })),
            ["urlDefaults"] = component.State.UrlDefaults.DeepClone(),
            ["model"] = JsonSerializer.SerializeToNode(component.State.Model),
        };
        if (component.State.Route is { } route) memo["route"] = route.DeepClone();
        var snapshot = new JsonObject { ["data"] = data, ["memo"] = memo }.ToJsonString();
        return (snapshot, signer.Protect(Digest(snapshot)));
    }

    static JsonNode Parse(string snapshot) => JsonNode.Parse(snapshot)!;

    internal JsonNode Verify(string snapshot, string checksum)
    {
        try
        {
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(signer.Unprotect(checksum)), Encoding.ASCII.GetBytes(Digest(snapshot))))
                throw new LiveException("The component snapshot has been tampered with.", StatusCodes.Status403Forbidden);
        }
        catch (CryptographicException) { throw new LiveException("The component snapshot has been tampered with.", StatusCodes.Status403Forbidden); }
        return Parse(snapshot);
    }

    (LiveComponent Component, LiveType Type) Restore(JsonNode root)
    {
        var memo = root["memo"]!;
        var componentType = registry.TypeOf(memo["name"]!.GetValue<string>()) ?? throw new LiveException("Unknown component.", StatusCodes.Status404NotFound);
        var component = Create(componentType);
        component.State.Id = memo["id"]!.GetValue<string>();
        component.State.Errors = new(memo["errors"].Deserialize<Dictionary<string, string[]>>() ?? [], StringComparer.OrdinalIgnoreCase);
        component.State.Children = memo["children"].Deserialize<Dictionary<string, LiveChild>>() ?? [];
        component.State.Islands = memo["islands"].Deserialize<Dictionary<string, LiveIsland>>() ?? [];
        component.State.Lazy = memo["lazy"]?.GetValue<bool>() ?? false;
        component.State.Route = memo["route"]?.DeepClone().AsObject();
        component.State.UrlDefaults = memo["urlDefaults"]?.DeepClone().AsObject() ?? new();
        component.State.Model = memo["model"]?.Deserialize<LiveModelBinding>();

        var type = LiveType.Of(componentType);
        var data = root["data"]!.AsObject();
        foreach (var prop in type.Properties)
            if (data.TryGetPropertyValue(prop.Name, out var value))
                prop.SetValue(component, value.Deserialize(prop.PropertyType, LiveJson.Options));
        return (component, type);
    }

    static string Digest(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    // ---- rendering ----

    async Task<string> RenderView(LiveComponent component)
    {
        var previous = scope.Value;
        var current = new RenderScope(component);
        scope.Value = current;
        component.State.IslandRenderer = new LiveIslandRenderer(component);
        if (component.State.IslandTarget is null)
            foreach (var key in current.Children.Where(c => c.Value.Island is null).Select(c => c.Key).ToArray())
                current.Children.Remove(key);
        try
        {
            var view = component.Render() ?? throw new InvalidOperationException($"Render() of live component '{component.Name}' returned null.");
            var html = view.Template is { } template
                ? BladeTemplate.Compile(template).Render(component)
                : await views.Render(view.Name!, component);
            component.State.Children = current.Children;
            return html;
        }
        finally { scope.Value = previous; }
    }

    string WithRootAttributes(LiveComponent component, string html, out string tag, bool includeSnapshot = true)
    {
        var match = RootTag().Match(html);
        if (!match.Success) throw new InvalidOperationException($"The view of live component '{component.Name}' must have one root HTML element.");
        tag = match.Groups["tag"].Value;
        var attributes = $" live:id=\"{component.Id}\"";
        if (includeSnapshot)
        {
            var (snapshot, checksum) = Snapshot(component);
            attributes += $" live:snapshot=\"{WebUtility.HtmlEncode(snapshot)}\" live:checksum=\"{WebUtility.HtmlEncode(checksum)}\"";
            if (component.State.Lazy) attributes += " live:lazy";
        }
        var at = match.Groups["tag"].Index + match.Groups["tag"].Length;
        var result = html[..at] + attributes + html[at..];
        var styles = LiveStyles.Render(component.Id, component.Styles);
        if (styles.Length == 0) return result;
        // Find the end of the opening tag without treating a quoted > as markup.
        char quote = '\0';
        for (var i = at + attributes.Length; i < result.Length; i++)
        {
            var c = result[i];
            if (quote != '\0') { if (c == quote) quote = '\0'; }
            else if (c is '\'' or '"') quote = c;
            else if (c == '>') return result.Insert(i + 1, styles);
        }
        throw new InvalidOperationException("A styled Live component needs a complete root element.");
    }

    [GeneratedRegex(@"^\s*(?:<!--.*?-->\s*)*<(?<tag>[a-zA-Z][\w:-]*)", RegexOptions.Singleline)]
    private static partial Regex RootTag();

    // ---- assets ----

    public IHtmlContent Scripts(bool csp = false, bool esm = false)
    {
        var context = accessor.HttpContext ?? throw new InvalidOperationException("Live.Scripts() must be called while rendering a page.");
        var token = services.GetRequiredService<IAntiforgery>().GetAndStoreTokens(context).RequestToken;
        var filename = LiveAssets.Name(csp, esm);
        var type = esm ? " type=\"module\"" : "";
        return new HtmlString(
            $"<meta name=\"live-token\" content=\"{WebUtility.HtmlEncode(token)}\" />" +
            "<style>[live\\:loading]:not([live\\:loading\\.remove]),[live\\:cloak]{display:none}</style>" +
            $"<script{type} src=\"/_live/{filename}?v={LiveAssets.Files[filename].Version}\" defer></script>");
    }
}

internal static class LiveJson
{
    // Models by id (like queued jobs), numbers accepted as strings (form inputs), LiveFile as its token.
    public static JsonSerializerOptions Options { get; } = new(JobSerializer.Options);
}

internal static class LiveAssets
{
    public static string Name(bool csp, bool esm) => $"live{(csp ? ".csp" : "")}{(esm ? ".esm" : "")}.js";

    public static readonly Dictionary<string, (byte[] Script, string Version)> Files =
        (from csp in new[] { false, true } from esm in new[] { false, true } select Name(csp, esm))
        .ToDictionary(name => name, name =>
        {
            using var stream = typeof(LiveAssets).Assembly.GetManifestResourceStream("DotBlaze.Live." + name)!;
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            var bytes = buffer.ToArray();
            return (bytes, Convert.ToHexString(SHA256.HashData(bytes))[..12].ToLowerInvariant());
        });
}

/// <summary>The /_live endpoints: component updates, file uploads, and the script.</summary>
internal static class LiveEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        foreach (var (filename, asset) in LiveAssets.Files)
        {
            app.MapGet("/_live/" + filename, (HttpContext context) =>
            {
                context.Response.Headers.CacheControl = context.Request.Query["v"] == asset.Version
                    ? "public, max-age=31536000, immutable" : "no-cache";
                return Results.Bytes(asset.Script, "text/javascript; charset=utf-8");
            });
        }

        app.MapPost("/_live/update", async (HttpContext context, IAntiforgery antiforgery, LiveManager live, ILogger<LiveManager> logger) =>
        {
            if (!await Csrf(context, antiforgery)) return Results.Json(new { message = "CSRF token mismatch." }, statusCode: 419);
            LiveRequest? request;
            try { request = await context.Request.ReadFromJsonAsync<LiveRequest>(); }
            catch (JsonException) { request = null; }
            if (request is null) return Results.BadRequest(new { message = "Invalid live request." });

            if (context.Request.Headers.Accept.ToString().Contains("application/x-ndjson", StringComparison.OrdinalIgnoreCase))
                return await LiveStreaming.Update(context, live, request, logger);
            try { return await live.Update(request); }
            catch (LiveException e) { return Results.Json(new { message = e.Message }, statusCode: e.Status); }
        });

        app.MapPost("/_live/batch", async (HttpContext context, IAntiforgery antiforgery, LiveManager live, ILogger<LiveManager> logger) =>
        {
            if (!await Csrf(context, antiforgery)) return Results.Json(new { message = "CSRF token mismatch." }, statusCode: 419);
            LiveBatchRequest? batch;
            try { batch = await context.Request.ReadFromJsonAsync<LiveBatchRequest>(); }
            catch (JsonException) { batch = null; }
            if (batch?.Components is not { Length: > 0 and <= 50 } requests || requests.Any(r => r is null))
                return Results.BadRequest(new { message = "A batch must contain 1 to 50 components." });
            var results = new List<object>();
            var body = context.Response.Body;
            try
            {
                foreach (var request in requests)
                {
                    context.Response.StatusCode = 200;
                    context.Response.ContentLength = null;
                    context.Response.ContentType = null;
                    await using var buffer = new MemoryStream();
                    context.Response.Body = buffer;
                    IResult result;
                    try { result = await live.Update(request); }
                    catch (Exception e) when (!context.RequestAborted.IsCancellationRequested)
                    {
                        var error = e is TargetInvocationException { InnerException: { } inner } ? inner : e;
                        var status = error switch { LiveException l => l.Status, AuthorizationException => 403, ModelNotFoundException => 404, HttpException h => h.StatusCode, _ => 500 };
                        if (status == 500) logger.LogError(error, "Live component update failed");
                        result = Results.Json(new { message = status == 500 ? "The component update failed." : error.Message }, statusCode: status);
                    }
                    await result.ExecuteAsync(context);
                    results.Add(new { status = context.Response.StatusCode, body = Encoding.UTF8.GetString(buffer.ToArray()) });
                }
            }
            finally
            {
                context.Response.Body = body;
                context.Response.StatusCode = 200;
                context.Response.ContentType = null;
                context.Response.ContentLength = null;
            }
            return Results.Json(new { components = results });
        });

        app.MapPost("/_live/upload", async (HttpContext context, IAntiforgery antiforgery, LiveUploads uploads, LiveManager live) =>
        {
            if (!await Csrf(context, antiforgery)) return Results.Json(new { message = "CSRF token mismatch." }, statusCode: 419);
            if (!context.Request.HasFormContentType) return Results.BadRequest(new { message = "Expected multipart form data." });
            var form = await context.Request.ReadFormAsync();
            if (await live.AuthorizeUpload(form["snapshot"], form["checksum"]) is { } refused) return refused;
            if (form.Files.Count == 0) return Results.BadRequest(new { message = "No file uploaded." });
            if (form.Files.Any(f => f.Length > uploads.MaxBytes))
                return Results.Json(new { message = $"The file may not be larger than {uploads.MaxBytes / 1024} kilobytes." }, statusCode: 413);

            var tokens = new List<string>();
            foreach (var file in form.Files) tokens.Add((await uploads.Save(file)).Token);
            return Results.Json(new { tokens });
        }).DisableAntiforgery();

        app.MapGet("/_live/preview", (string token, LiveUploads uploads, HttpContext context) =>
        {
            var file = uploads.Find(token);
            if (file is null || file.PreviewContentType() is not { } contentType) return Results.NotFound();
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers.CacheControl = "private, no-store";
            return Results.File(file.OpenRead(), contentType);
        });
    }

    static async Task<bool> Csrf(HttpContext context, IAntiforgery antiforgery)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(context);
            return true;
        }
        catch (AntiforgeryValidationException) { return false; }
    }
}
