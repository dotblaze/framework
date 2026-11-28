using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;

namespace DotBlaze.ArtificialIntelligence;

internal static class ProviderTools
{
    internal static JsonObject OpenAi(AITool tool) => tool switch
    {
        AIFunctionDeclaration f => new()
        {
            ["type"] = "function", ["name"] = f.Name, ["description"] = f.Description,
            ["parameters"] = JsonSerializer.SerializeToNode(f.JsonSchema), ["strict"] = false,
        },
        HostedWebSearchTool => Options(tool, new() { ["type"] = "web_search" }),
        HostedFileSearchTool f => Options(tool, new()
        {
            ["type"] = "file_search", ["vector_store_ids"] = Stores(f.Inputs),
            ["max_num_results"] = Limit(f.MaximumResultCount),
        }),
        HostedCodeInterpreterTool c => Options(tool, new()
        {
            ["type"] = "code_interpreter",
            ["container"] = new JsonObject { ["type"] = "auto", ["file_ids"] = Files(c.Inputs) },
        }),
        _ => throw new NotSupportedException($"Unsupported OpenAI tool: {tool.GetType().Name}."),
    };

    internal static JsonObject Anthropic(AITool tool) => tool switch
    {
        AIFunctionDeclaration f => new() { ["name"] = f.Name, ["description"] = f.Description, ["input_schema"] = JsonSerializer.SerializeToNode(f.JsonSchema) },
        HostedWebSearchTool => Options(tool, new() { ["type"] = "web_search_20250305", ["name"] = "web_search" }),
        HostedWebFetchTool => WebFetch(tool),
        HostedCodeInterpreterTool c when c.Inputs is not { Count: > 0 } =>
            Options(tool, new() { ["type"] = "code_execution_20250825", ["name"] = "code_execution" }),
        _ => throw new NotSupportedException($"Unsupported Anthropic tool or inputs: {tool.GetType().Name}."),
    };

    internal static JsonObject Gemini(AITool tool) => tool switch
    {
        HostedWebSearchTool => new() { ["googleSearch"] = Options(tool, new()) },
        HostedWebFetchTool when tool.AdditionalProperties.Count == 0 => new() { ["urlContext"] = new JsonObject() },
        HostedCodeInterpreterTool c when c.Inputs is not { Count: > 0 } => new() { ["codeExecution"] = Options(tool, new()) },
        HostedFileSearchTool f when f.MaximumResultCount is null => new()
        {
            ["fileSearch"] = Options(tool, new() { ["fileSearchStoreNames"] = Stores(f.Inputs) }),
        },
        _ => throw new NotSupportedException($"Unsupported Gemini tool or options: {tool.GetType().Name}."),
    };

    static JsonObject WebFetch(AITool tool)
    {
        var body = Options(tool, new() { ["type"] = "web_fetch_20250910", ["name"] = "web_fetch" });
        if (body["allowed_domains"] is not null && body["blocked_domains"] is not null)
            throw new ArgumentException("Web fetch allowed_domains and blocked_domains are mutually exclusive.");
        foreach (var key in new[] { "max_uses", "max_content_tokens" })
            if (body[key] is { } value && (!int.TryParse(value.ToString(), out var count) || count < 1))
                throw new ArgumentException($"Web fetch {key} must be a positive integer.");
        foreach (var key in new[] { "allowed_domains", "blocked_domains" })
            if (body[key] is { } domains && (domains is not JsonArray list || list.Count == 0
                || list.Any(domain => domain is not JsonValue value || !value.TryGetValue<string>(out var text) || string.IsNullOrWhiteSpace(text))))
                throw new ArgumentException($"Web fetch {key} must be a nonempty list of domains.");
        return body;
    }

    static JsonObject Options(AITool tool, JsonObject body)
    {
        foreach (var (key, value) in tool.AdditionalProperties)
        {
            if (key is "type" or "name") throw new ArgumentException("Provider tool type/name cannot be overridden.");
            body[key] = JsonSerializer.SerializeToNode(value);
        }
        return body;
    }

    static int? Limit(int? count) => count is < 1 or > 50 ? throw new ArgumentOutOfRangeException(nameof(count)) : count;
    static JsonArray Stores(IList<AIContent>? inputs)
    {
        if (inputs is not { Count: > 0 } || inputs.Any(c => c is not HostedVectorStoreContent))
            throw new ArgumentException("File search requires hosted vector store references.");
        return new(inputs.Cast<HostedVectorStoreContent>().Select(c => JsonValue.Create(c.VectorStoreId)).ToArray());
    }

    static JsonArray Files(IList<AIContent>? inputs)
    {
        if (inputs?.Any(c => c is not HostedFileContent) == true)
            throw new ArgumentException("OpenAI code execution inputs must be hosted file references.");
        return new((inputs ?? []).Cast<HostedFileContent>().Select(c => JsonValue.Create(c.FileId)).ToArray());
    }

    internal static AIContent Content(string provider, string name, string id, JsonElement raw, bool result = false)
    {
        AIContent content = result ? new ToolResultContent(id) : new ToolCallContent(id);
        content.AdditionalProperties = new()
        {
            ["dotblaze.tool.name"] = name,
            ["dotblaze.provider." + provider] = raw.Clone(),
        };
        return content;
    }

    internal static JsonNode? Replay(AIContent content, string provider) =>
        content.AdditionalProperties?.TryGetValue("dotblaze.provider." + provider, out var value) == true
            ? JsonSerializer.SerializeToNode(value) : null;

    internal static AIContent Citations(JsonElement value) => new()
    {
        AdditionalProperties = new() { ["dotblaze.citations"] = value.Clone() },
    };

    internal static bool IsMetadata(AIContent content) =>
        content.GetType() == typeof(AIContent) && content.AdditionalProperties?.ContainsKey("dotblaze.citations") == true;

    internal static TextContent Text(string? text, JsonElement source, string citations = "citations") =>
        new(text)
        {
            AdditionalProperties = source.TryGetProperty(citations, out var annotations)
                ? new() { ["dotblaze.citations"] = annotations.Clone() } : null,
        };
}
