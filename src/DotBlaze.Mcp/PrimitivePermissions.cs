using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;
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

    internal static async ValueTask<bool> Allowed(Type? type, IServiceProvider services, ClaimsPrincipal? user, CancellationToken ct)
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
                if (await Allowed(Tools.GetValueOrDefault(tool.Name), r.Services!, r.User, ct)) visible.Add(tool);
            result.Tools = visible;
            var cache = Hint(server, "tools/list");
            result.TimeToLive = cache.TimeToLive; result.CacheScope = cache.Scope;
            return result;
        });
        filters.CallToolFilters.Add(next => async (r, ct) =>
        {
            if (!await Allowed(Tools.GetValueOrDefault(r.Params.Name), r.Services!, r.User, ct))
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
                if (await Allowed(Prompts.GetValueOrDefault(prompt.Name), r.Services!, r.User, ct)) visible.Add(prompt);
            result.Prompts = visible;
            var cache = Hint(server, "prompts/list");
            result.TimeToLive = cache.TimeToLive; result.CacheScope = cache.Scope;
            return result;
        });
        filters.GetPromptFilters.Add(next => async (r, ct) =>
        {
            if (!await Allowed(Prompts.GetValueOrDefault(r.Params.Name), r.Services!, r.User, ct)) throw Unavailable();
            return await InScope(r, () => next(r, ct));
        });
        filters.ListResourcesFilters.Add(next => async (r, ct) =>
        {
            var result = await InScope(r, () => next(r, ct));
            var visible = new List<ModelContextProtocol.Protocol.Resource>();
            foreach (var resource in result.Resources)
                if (await Allowed(Resources.FirstOrDefault(x => x.Resource.IsMatch(resource.Uri)).Type, r.Services!, r.User, ct)) visible.Add(resource);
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
                if (await Allowed(Resources.FirstOrDefault(x => x.Resource.ProtocolResourceTemplate.UriTemplate == resource.UriTemplate).Type, r.Services!, r.User, ct)) visible.Add(resource);
            result.ResourceTemplates = visible;
            var cache = Hint(server, "resources/templates/list");
            result.TimeToLive = cache.TimeToLive; result.CacheScope = cache.Scope;
            return result;
        });
        filters.ReadResourceFilters.Add(next => async (r, ct) =>
        {
            if (!await Allowed(Resources.FirstOrDefault(x => x.Resource.IsMatch(r.Params.Uri)).Type, r.Services!, r.User, ct)) throw Unavailable();
            var result = await InScope(r, () => next(r, ct));
            var cache = Hint(server, "resources/read");
            result.TimeToLive ??= cache.TimeToLive; result.CacheScope ??= cache.Scope;
            return result;
        });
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
