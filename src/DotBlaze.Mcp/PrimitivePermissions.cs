using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace DotBlaze.Mcp;

internal sealed class PrimitivePermissions
{
    internal Dictionary<string, Type> Tools { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, Type> Prompts { get; } = new(StringComparer.Ordinal);
    internal List<(McpServerResource Resource, Type Type)> Resources { get; } = [];

    /// <summary>May this caller see and use the primitive? Its [Authorize] attributes and <see cref="IConditionalPrimitive"/> must both agree.</summary>
    internal static async ValueTask<bool> Allowed(IMcpServerPrimitive? primitive, Type? type, IServiceProvider services, ClaimsPrincipal? user, CancellationToken ct) =>
        (primitive is null || await Authorized(primitive.Metadata, services, user)) && await Registered(type, services, user, ct);

    /// <summary>The attributes of the primitive's class and method, evaluated like ASP.NET Core does for an endpoint.</summary>
    static async ValueTask<bool> Authorized(IReadOnlyList<object> metadata, IServiceProvider services, ClaimsPrincipal? user)
    {
        if (metadata.OfType<IAllowAnonymous>().Any()) return true;
        var attributes = metadata.OfType<IAuthorizeData>().ToArray();
        var policies = metadata.OfType<AuthorizationPolicy>().ToArray();
        var requirements = metadata.OfType<IAuthorizationRequirementData>().SelectMany(d => d.GetRequirements()).ToArray();
        if (attributes.Length + policies.Length + requirements.Length == 0) return true;
        // Without the authorization services nobody can be authorized.
        if (services.GetService<IAuthorizationPolicyProvider>() is not { } provider || services.GetService<IAuthorizationService>() is not { } authorization) return false;
        var policy = await AuthorizationPolicy.CombineAsync(provider, attributes, policies);
        if (requirements.Length > 0)
        {
            var extra = new AuthorizationPolicyBuilder().AddRequirements(requirements).Build();
            policy = policy is null ? extra : AuthorizationPolicy.Combine(policy, extra);
        }
        return policy is null || (await authorization.AuthorizeAsync(user ?? new ClaimsPrincipal(new ClaimsIdentity()), null, policy)).Succeeded;
    }

    static async ValueTask<bool> Registered(Type? type, IServiceProvider services, ClaimsPrincipal? user, CancellationToken ct)
    {
        if (type is null || !typeof(IConditionalPrimitive).IsAssignableFrom(type)) return true;
        var allowed = false;
        await ServiceScope.Use(services, async () =>
        {
            var primitive = ActivatorUtilities.CreateInstance(services, type);
            try { allowed = await ((IConditionalPrimitive)primitive).ShouldRegister(user, ct); }
            finally
            {
                if (primitive is IAsyncDisposable asyncDisposable) await asyncDisposable.DisposeAsync();
                else if (primitive is IDisposable disposable) disposable.Dispose();
            }
        });
        return allowed;
    }

    internal void Configure(McpServerOptions options, Server server)
    {
        var filters = options.Filters.Request;
        filters.ListToolsFilters.Add(next => async (r, ct) =>
        {
            var result = await InScope(r, () => next(r, ct));
            var visible = new List<ModelContextProtocol.Protocol.Tool>();
            foreach (var tool in result.Tools)
                if (await Allowed(options.ToolCollection?.FirstOrDefault(t => t.ProtocolTool.Name == tool.Name), Tools.GetValueOrDefault(tool.Name), r.Services!, r.User, ct)) visible.Add(tool);
            result.Tools = visible;
            var cache = Hint(server, "tools/list");
            result.TimeToLive = cache.TimeToLive; result.CacheScope = cache.Scope;
            return result;
        });
        filters.CallToolFilters.Add(next => async (r, ct) =>
        {
            if (!await Allowed(options.ToolCollection?.FirstOrDefault(t => t.ProtocolTool.Name == r.Params.Name), Tools.GetValueOrDefault(r.Params.Name), r.Services!, r.User, ct))
                throw Unavailable();
            var tool = options.ToolCollection?.FirstOrDefault(t => t.ProtocolTool.Name == r.Params.Name)?.ProtocolTool;
            if (tool is not null && !Valid(tool.InputSchema, JsonSerializer.SerializeToElement(r.Params.Arguments ?? new Dictionary<string, JsonElement>())))
                return Responses.Error("Arguments do not match the tool input schema.");
            var result = await InScope(r, () => next(r, ct));
            if (tool?.OutputSchema is { } schema && result.IsError != true &&
                !Valid(schema, result.StructuredContent))
                return Responses.Error("Tool result does not match its output schema.");
            return result;
        });
        filters.ListPromptsFilters.Add(next => async (r, ct) =>
        {
            var result = await InScope(r, () => next(r, ct));
            var visible = new List<ModelContextProtocol.Protocol.Prompt>();
            foreach (var prompt in result.Prompts)
                if (await Allowed(options.PromptCollection?.FirstOrDefault(p => p.ProtocolPrompt.Name == prompt.Name), Prompts.GetValueOrDefault(prompt.Name), r.Services!, r.User, ct)) visible.Add(prompt);
            result.Prompts = visible;
            var cache = Hint(server, "prompts/list");
            result.TimeToLive = cache.TimeToLive; result.CacheScope = cache.Scope;
            return result;
        });
        filters.GetPromptFilters.Add(next => async (r, ct) =>
        {
            if (!await Allowed(options.PromptCollection?.FirstOrDefault(p => p.ProtocolPrompt.Name == r.Params.Name), Prompts.GetValueOrDefault(r.Params.Name), r.Services!, r.User, ct)) throw Unavailable();
            return await InScope(r, () => next(r, ct));
        });
        filters.ListResourcesFilters.Add(next => async (r, ct) =>
        {
            var result = await InScope(r, () => next(r, ct));
            var visible = new List<ModelContextProtocol.Protocol.Resource>();
            foreach (var resource in result.Resources)
                if (await Allowed(Resource(resource.Uri), TypeOf(Resource(resource.Uri)), r.Services!, r.User, ct)) visible.Add(resource);
            result.Resources = visible;
            var cache = Hint(server, "resources/list");
            result.TimeToLive = cache.TimeToLive; result.CacheScope = cache.Scope;
            return result;
        });
        filters.ListResourceTemplatesFilters.Add(next => async (r, ct) =>
        {
            var result = await InScope(r, () => next(r, ct));
            var visible = new List<ResourceTemplate>();
            foreach (var resource in result.ResourceTemplates)
            {
                var primitive = options.ResourceCollection?.FirstOrDefault(x => x.ProtocolResourceTemplate.UriTemplate == resource.UriTemplate);
                if (await Allowed(primitive, TypeOf(primitive), r.Services!, r.User, ct)) visible.Add(resource);
            }
            result.ResourceTemplates = visible;
            var cache = Hint(server, "resources/templates/list");
            result.TimeToLive = cache.TimeToLive; result.CacheScope = cache.Scope;
            return result;
        });
        filters.ReadResourceFilters.Add(next => async (r, ct) =>
        {
            // The SDK compares URIs, not text (FILES://Guide is files://guide), so ask it which resource it will serve.
            var primitive = r.MatchedPrimitive as McpServerResource ?? Resource(r.Params.Uri);
            if (!await Allowed(primitive, TypeOf(primitive), r.Services!, r.User, ct)) throw Unavailable();
            var result = await InScope(r, () => next(r, ct));
            var cache = Hint(server, "resources/read");
            result.TimeToLive ??= cache.TimeToLive; result.CacheScope ??= cache.Scope;
            return result;
        });

        // The resource the SDK serves for a URI: an exact one wins over a template, whatever the registration order.
        McpServerResource? Resource(string uri) =>
            options.ResourceCollection?.FirstOrDefault(x => !x.IsTemplated && x.ProtocolResourceTemplate.UriTemplate == uri)
            ?? options.ResourceCollection?.FirstOrDefault(x => x.IsMatch(uri));
        Type? TypeOf(McpServerResource? resource) => Resources.FirstOrDefault(x => ReferenceEquals(x.Resource, resource)).Type;
    }

    internal static bool Valid(JsonElement schema, JsonElement? value) =>
        JsonSchema.FromText(schema.GetRawText()).Evaluate(value ?? JsonSerializer.SerializeToElement<object?>(null)).IsValid;

    internal static McpProtocolException Unavailable() => new("Primitive is not available.", McpErrorCode.InvalidParams);
    static CacheHint Hint(Server server, string method) => server.CacheHints.TryGetValue(method, out var hint)
        ? hint : new(server.CacheTimeToLive, server.CacheScope);

    internal static async ValueTask<T> InScope<T>(MessageContext request, Func<ValueTask<T>> action)
    {
        T result = default!;
        await ServiceScope.Use(request.Services!, async () => result = await action());
        return result;
    }
}
