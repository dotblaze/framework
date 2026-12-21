using System.ComponentModel;
using System.Text;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace DotBlaze.Mcp;

internal static class ToolCatalog
{
    internal static void Configure(McpServerOptions options, Server definition, IServiceProvider services)
    {
        if (definition.SearchableTools.Length == 0) return;
        if (definition.MaxToolCalls < 1 || definition.MaxToolOutputBytes < 1)
            throw new InvalidOperationException("Tool catalog limits must be positive.");
        var tools = definition.SearchableTools.SelectMany(type => Server.CreateTools(type, services).Select(tool => (Tool: tool, Type: type)))
            .ToDictionary(x => x.Tool.ProtocolTool.Name, StringComparer.Ordinal);
        options.ToolCollection!.Add(McpServerTool.Create(Search, new() { Name = "search_tools", Description = "Search the available tool catalog by name, description or input schema." }));
        options.ToolCollection.Add(McpServerTool.Create(Execute, new() { Name = "execute_tools", Description = "Execute tools discovered with search_tools. Calls run sequentially." }));

        async Task<CallToolResult> Search(string query, RequestContext<CallToolRequestParams> request, CancellationToken ct)
        {
            if (query.Length > 1000) return Responses.Error("Search query must be at most 1000 characters.");
            var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var found = new List<ModelContextProtocol.Protocol.Tool>();
            foreach (var item in tools.Values)
            {
                var tool = item.Tool.ProtocolTool;
                if (terms.All(term => $"{tool.Name} {tool.Description} {tool.InputSchema}".Contains(term, StringComparison.OrdinalIgnoreCase)) &&
                    await PrimitivePermissions.Allowed(item.Tool, item.Type, request.Services!, request.User, ct)) found.Add(tool);
            }
            var result = Responses.Structured(new { tools = found });
            return Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(result)) > definition.MaxToolOutputBytes
                ? Responses.Error("Search output exceeds the catalog limit; use a more specific query.") : result;
        }

        async Task<CallToolResult> Execute(CatalogCall[] calls, RequestContext<CallToolRequestParams> request, CancellationToken ct)
        {
            if (calls.Length is 0 || calls.Length > definition.MaxToolCalls) return Responses.Error($"Supply between 1 and {definition.MaxToolCalls} calls.");
            // Validate the whole batch before any tool can produce side effects.
            foreach (var call in calls)
                if (call is null || !tools.TryGetValue(call.Name, out var item) ||
                    !await PrimitivePermissions.Allowed(item.Tool, item.Type, request.Services!, request.User, ct) ||
                    !PrimitivePermissions.Valid(item.Tool.ProtocolTool.InputSchema, JsonSerializer.SerializeToElement(call.Arguments)))
                    return Responses.Error("A catalog call is unavailable or its arguments are invalid.");
            var results = new List<CallToolResult>();
            var bytes = 0;
            foreach (var call in calls)
            {
                var tool = tools[call.Name].Tool;
                var context = new RequestContext<CallToolRequestParams>(request.Server, request.JsonRpcRequest,
                    new() { Name = call.Name, Arguments = call.Arguments, Meta = request.Params.Meta }) { Services = request.Services };
                var result = await tool.InvokeAsync(context, ct);
                if (tool.ProtocolTool.OutputSchema is { } schema && result.IsError != true && !PrimitivePermissions.Valid(schema, result.StructuredContent))
                    result = Responses.Error("Tool result does not match its output schema.");
                bytes += Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(result));
                if (bytes > definition.MaxToolOutputBytes)
                    return Responses.Error("Catalog output limit exceeded. Earlier calls have already executed; do not retry mutating calls blindly.");
                results.Add(result);
            }
            var response = Responses.Structured(new { results });
            return Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(response)) > definition.MaxToolOutputBytes
                ? Responses.Error("Catalog output limit exceeded. Calls have already executed; do not retry mutating calls blindly.") : response;
        }
    }
}

public sealed record CatalogCall([property: Description("The discovered tool name.")] string Name,
    Dictionary<string, JsonElement> Arguments);
