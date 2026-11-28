using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace DotBlaze.ArtificialIntelligence;

/// <summary>A native HTTP gateway for Anthropic's Messages API.</summary>
public sealed class AnthropicGateway(IHttpClientFactory http) : IAiGateway
{
    /// <summary>Server-tool turns paused with <c>pause_turn</c> are resumed automatically, up to this many times.</summary>
    public const int MaxPauseContinuations = 5;

    public IChatClient CreateChatClient(string provider, IConfigurationSection configuration, string? model = null) =>
        new PauseTurnClient(new Client(http, provider, configuration, model));

    /// <summary>Resends the paused assistant turn so long-running server tools (web search, code execution) can finish.</summary>
    sealed class PauseTurnClient(IChatClient inner) : DelegatingChatClient(inner)
    {
        static readonly ChatFinishReason Paused = new("pause_turn");

        public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var history = messages.ToList();
            ChatResponse? combined = null;
            for (var attempt = 0; ; attempt++)
            {
                var response = await base.GetResponseAsync(history, options, cancellationToken);
                if (combined is null) combined = response;
                else
                {
                    foreach (var message in response.Messages) combined.Messages.Add(message);
                    if (response.Usage is { } usage) (combined.Usage ??= new()).Add(usage);
                    combined.FinishReason = response.FinishReason;
                    combined.ResponseId = response.ResponseId;
                    combined.RawRepresentation = response.RawRepresentation;
                }
                if (response.FinishReason != Paused) return combined;
                if (attempt == MaxPauseContinuations) throw new InvalidDataException("Anthropic paused its server-tool run too many times.");
                history.AddRange(response.Messages);
            }
        }

        public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var history = messages.ToList();
            for (var attempt = 0; ; attempt++)
            {
                List<ChatResponseUpdate> updates = [];
                var paused = false;
                await foreach (var update in base.GetStreamingResponseAsync(history, options, cancellationToken))
                {
                    updates.Add(update);
                    if (update.FinishReason == Paused)
                    {
                        paused = true;
                        update.FinishReason = null;
                    }
                    yield return update;
                }
                if (!paused) yield break;
                if (attempt == MaxPauseContinuations) throw new InvalidDataException("Anthropic paused its server-tool run too many times.");
                history.AddRange(updates.ToChatResponse().Messages);
            }
        }
    }

    sealed class Client(IHttpClientFactory http, string provider, IConfigurationSection config, string? model)
        : HttpChatClient(http, provider, config, "anthropic", "claude-sonnet-4-5", model)
    {
        protected override HttpRequestMessage Request(IReadOnlyList<ChatMessage> messages, ChatOptions options, bool stream)
        {
            if (options.Seed is not null || options.FrequencyPenalty is not null || options.PresencePenalty is not null)
                throw new NotSupportedException("Anthropic does not support seed, frequency penalty, or presence penalty options.");
            var history = new JsonArray();
            foreach (var message in messages.Where(m => !IsSystem(m)))
            {
                if (message.Role != ChatRole.Assistant && message.Role != ChatRole.User && message.Role != ChatRole.Tool)
                    throw new NotSupportedException($"Unsupported chat role '{message.Role}'.");
                AddMessage(history, message.Role == ChatRole.Assistant ? "assistant" : "user", "content",
                    new JsonArray(message.Contents.Where(c => !ProviderTools.IsMetadata(c)).Select(Block).ToArray()));
            }
            var body = new JsonObject
            {
                ["model"] = options.ModelId, ["messages"] = history,
                ["max_tokens"] = options.MaxOutputTokens ?? 4096, ["stream"] = stream,
            };
            var container = messages.Select(m => m.AdditionalProperties?.TryGetValue("dotblaze.anthropic.container", out var value) == true ? value : null)
                .LastOrDefault(value => value is not null);
            if (container is not null) body["container"] = Node(container);
            var system = SystemText(messages, options);
            if (system.Count > 0) body["system"] = string.Join("\n", system.Select(p => p!["text"]!.GetValue<string>()));
            if (options.AdditionalProperties?.TryGetValue(AiChatOptions.CachePrompt, out var cache) == true && cache is true)
            {
                // Top-level automatic caching: the API places the breakpoint on the last cacheable block.
                var control = new JsonObject { ["type"] = "ephemeral" };
                if (options.AdditionalProperties.TryGetValue(AiChatOptions.CacheTtl, out var ttl) && ttl is string lifetime)
                    control["ttl"] = lifetime is "5m" or "1h" ? lifetime : throw new ArgumentException("Anthropic cache TTL must be 5m or 1h.");
                body["cache_control"] = control;
            }
            if (options.Temperature is { } temperature) body["temperature"] = temperature;
            if (options.TopP is { } topP) body["top_p"] = topP;
            if (options.TopK is { } topK) body["top_k"] = topK;
            if (options.StopSequences?.Count > 0) body["stop_sequences"] = Node(options.StopSequences);
            if (options.Tools?.Count > 0)
            {
                body["tools"] = new JsonArray(options.Tools.Select(t => (JsonNode)ProviderTools.Anthropic(t)).ToArray());
                var choice = options.ToolMode switch
                {
                    NoneChatToolMode => new JsonObject { ["type"] = "none" },
                    RequiredChatToolMode { RequiredFunctionName: { } name } => new JsonObject { ["type"] = "tool", ["name"] = name },
                    RequiredChatToolMode => new JsonObject { ["type"] = "any" },
                    _ => new JsonObject { ["type"] = "auto" },
                };
                if (options.AllowMultipleToolCalls is { } multiple) choice["disable_parallel_tool_use"] = !multiple;
                body["tool_choice"] = choice;
            }
            if (options.ResponseFormat is ChatResponseFormatJson json)
            {
                if (json.Schema is not { } schema)
                    throw new NotSupportedException("Anthropic structured output requires a JSON schema. Use Structured<T>() or ForJsonSchema().");
                body["output_config"] = new JsonObject
                {
                    ["format"] = new JsonObject { ["type"] = "json_schema", ["schema"] = OutputSchema(schema) },
                };
            }
            ProviderReasoning.Anthropic(body, options);
            var request = Post("messages", body);
            request.Headers.Add("x-api-key", Key);
            request.Headers.Add("anthropic-version", "2023-06-01");
            return request;
        }

        static JsonNode Block(AIContent content) => ProviderTools.Replay(content, "anthropic") ?? content switch
        {
            TextContent t => new JsonObject { ["type"] = "text", ["text"] = t.Text },
            FunctionCallContent f => new JsonObject { ["type"] = "tool_use", ["id"] = f.CallId, ["name"] = f.Name, ["input"] = Node(f.Arguments ?? new Dictionary<string, object?>()) },
            FunctionResultContent r => new JsonObject { ["type"] = "tool_result", ["tool_use_id"] = r.CallId, ["content"] = ResultText(r), ["is_error"] = r.Exception is not null },
            TextReasoningContent r when r.ProtectedData is not null => new JsonObject { ["type"] = "thinking", ["thinking"] = r.Text, ["signature"] = r.ProtectedData },
            DataContent d when d.MediaType.StartsWith("image/", StringComparison.Ordinal) || d.MediaType == "application/pdf" =>
                new JsonObject
                {
                    ["type"] = d.MediaType == "application/pdf" ? "document" : "image",
                    ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = d.MediaType, ["data"] = Convert.ToBase64String(d.Data.Span) },
                },
            UriContent u when u.MediaType.StartsWith("image/", StringComparison.Ordinal) || u.MediaType == "application/pdf" =>
                new JsonObject
                {
                    ["type"] = u.MediaType == "application/pdf" ? "document" : "image",
                    ["source"] = new JsonObject { ["type"] = "url", ["url"] = u.Uri.ToString() },
                },
            _ => throw new NotSupportedException($"Anthropic does not support this content: {content.GetType().Name}."),
        };

        protected override ChatResponse ParseResponse(JsonElement response)
        {
            var contents = response.GetProperty("content").EnumerateArray().Select(Content).ToList();
            return new(new ChatMessage(ChatRole.Assistant, contents)
            {
                MessageId = String(response, "id"),
                AdditionalProperties = response.TryGetProperty("container", out var container) && container.ValueKind == JsonValueKind.Object
                    ? new() { ["dotblaze.anthropic.container"] = container.GetProperty("id").GetString() } : null,
            })
            {
                ResponseId = String(response, "id"), ModelId = String(response, "model"),
                FinishReason = Finish(response.GetProperty("stop_reason").GetString()),
                Usage = response.TryGetProperty("usage", out var usage) ? Usage(usage) : null,
                RawRepresentation = response.Clone(),
            };
        }

        static AIContent Content(JsonElement block) => block.GetProperty("type").GetString() switch
        {
            "text" => ProviderTools.Text(block.GetProperty("text").GetString(), block),
            "tool_use" => new FunctionCallContent(block.GetProperty("id").GetString()!, block.GetProperty("name").GetString()!, Arguments(block.GetProperty("input"))),
            "thinking" => new TextReasoningContent(block.GetProperty("thinking").GetString()) { ProtectedData = block.GetProperty("signature").GetString() },
            "redacted_thinking" => new TextReasoningContent("") { AdditionalProperties = new() { ["dotblaze.provider.anthropic"] = block.Clone() } },
            "server_tool_use" => ProviderTools.Content("anthropic", block.GetProperty("name").GetString()!, block.GetProperty("id").GetString()!, block),
            "web_fetch_tool_result" or "web_search_tool_result" or "code_execution_tool_result" or "bash_code_execution_tool_result" or "text_editor_code_execution_tool_result" =>
                ProviderTools.Content("anthropic", block.GetProperty("type").GetString()!, block.GetProperty("tool_use_id").GetString()!, block, result: true),
            _ => throw new NotSupportedException($"Unsupported Anthropic response block '{String(block, "type")}'."),
        };

        protected override async IAsyncEnumerable<ChatResponseUpdate> ParseStream(Stream stream, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var blocks = new Dictionary<int, PendingBlock>();
            string? id = null, model = null;
            JsonObject usage = new();
            ChatFinishReason? finish = null;
            string? containerId = null;
            await foreach (var data in Events(stream, cancellationToken))
            {
                switch (String(data, "type"))
                {
                    case "message_start":
                        var message = data.GetProperty("message");
                        id = message.GetProperty("id").GetString();
                        model = String(message, "model");
                        if (message.TryGetProperty("container", out var initialContainer) && initialContainer.ValueKind == JsonValueKind.Object)
                            containerId = String(initialContainer, "id");
                        if (message.TryGetProperty("usage", out var initial)) usage = JsonNode.Parse(initial.GetRawText())!.AsObject();
                        break;
                    case "content_block_start":
                        var block = data.GetProperty("content_block");
                        var pending = new PendingBlock(block);
                        blocks.Add(data.GetProperty("index").GetInt32(), pending);
                        if (pending.Type == "text" && String(block, "text") is { Length: > 0 } text)
                            yield return Update([ProviderTools.Text(text, block)], id, model);
                        break;
                    case "content_block_delta":
                        var current = blocks[data.GetProperty("index").GetInt32()];
                        var delta = data.GetProperty("delta");
                        switch (String(delta, "type"))
                        {
                            case "text_delta":
                                yield return Update([new TextContent(delta.GetProperty("text").GetString())], id, model);
                                break;
                            case "input_json_delta": current.Json.Append(delta.GetProperty("partial_json").GetString()); break;
                            case "thinking_delta": current.Thinking.Append(delta.GetProperty("thinking").GetString()); break;
                            case "signature_delta": current.Signature.Append(delta.GetProperty("signature").GetString()); break;
                            case "citations_delta":
                                yield return Update([ProviderTools.Citations(delta.GetProperty("citation"))], id, model);
                                break;
                            default: throw new NotSupportedException($"Unsupported Anthropic stream delta '{String(delta, "type")}'.");
                        }
                        break;
                    case "content_block_stop":
                        var index = data.GetProperty("index").GetInt32();
                        var completed = blocks[index];
                        blocks.Remove(index);
                        if (completed.Type == "tool_use")
                        {
                            using var input = JsonDocument.Parse(completed.Json.Length > 0 ? completed.Json.ToString() : completed.Block.GetProperty("input").GetRawText());
                            yield return Update([new FunctionCallContent(completed.Block.GetProperty("id").GetString()!,
                                completed.Block.GetProperty("name").GetString()!, Arguments(input.RootElement))], id, model);
                        }
                        else if (completed.Type == "thinking")
                            yield return Update([new TextReasoningContent(completed.Thinking.ToString()) { ProtectedData = completed.Signature.ToString() }], id, model);
                        else if (completed.Type == "redacted_thinking")
                            yield return Update([Content(completed.Block)], id, model);
                        else if (completed.Type == "server_tool_use" || completed.Type.EndsWith("_tool_result", StringComparison.Ordinal))
                        {
                            var hosted = JsonNode.Parse(completed.Block.GetRawText())!.AsObject();
                            if (completed.Json.Length > 0) hosted["input"] = JsonNode.Parse(completed.Json.ToString());
                            yield return Update([Content(JsonSerializer.SerializeToElement(hosted))], id, model);
                        }
                        else if (completed.Type != "text")
                            throw new NotSupportedException($"Unsupported Anthropic stream block '{completed.Type}'.");
                        break;
                    case "message_delta":
                        var messageDelta = data.GetProperty("delta");
                        if (String(messageDelta, "stop_reason") is { } reason) finish = Finish(reason);
                        if (messageDelta.TryGetProperty("container", out var nextContainer) && nextContainer.ValueKind == JsonValueKind.Object)
                            containerId = String(nextContainer, "id");
                        if (data.TryGetProperty("usage", out var counts))
                            foreach (var count in counts.EnumerateObject()) usage[count.Name] = Node(count.Value);
                        break;
                    case "message_stop":
                        if (id is null || blocks.Count > 0 || finish is null) throw new InvalidDataException("Anthropic returned an incomplete message.");
                        var final = Update([new UsageContent(Usage(JsonSerializer.SerializeToElement(usage)))], id, model);
                        final.FinishReason = finish;
                        if (containerId is not null) final.AdditionalProperties = new() { ["dotblaze.anthropic.container"] = containerId };
                        yield return final;
                        yield break;
                    case "ping": break;
                    default: throw new NotSupportedException($"Unsupported Anthropic stream event '{String(data, "type")}'.");
                }
            }
            throw new InvalidDataException("The Anthropic stream ended before message_stop.");
        }

        ChatResponseUpdate Update(IList<AIContent> contents, string? id, string? model) => new(ChatRole.Assistant, contents)
        {
            MessageId = id, ResponseId = id, ModelId = model,
        };

        static ChatFinishReason Finish(string? reason) => reason switch
        {
            "end_turn" or "stop_sequence" => ChatFinishReason.Stop,
            "tool_use" => ChatFinishReason.ToolCalls,
            "max_tokens" => ChatFinishReason.Length,
            "pause_turn" => new("pause_turn"),
            null => throw new JsonException("Anthropic did not return a stop reason."),
            _ => new(reason),
        };

        static UsageDetails Usage(JsonElement counts)
        {
            var input = Count(counts, "input_tokens");
            var read = Count(counts, "cache_read_input_tokens");
            var write = Count(counts, "cache_creation_input_tokens");
            if (input is not null) input += (read ?? 0) + (write ?? 0);
            var output = Count(counts, "output_tokens");
            return new()
            {
                InputTokenCount = input, OutputTokenCount = output, TotalTokenCount = input + output,
                CachedInputTokenCount = read,
                AdditionalCounts = write is { } tokens ? new() { ["cache_creation_input_tokens"] = tokens } : null,
            };
        }

        sealed class PendingBlock(JsonElement block)
        {
            public JsonElement Block { get; } = block.Clone();
            public string Type { get; } = block.GetProperty("type").GetString()!;
            public StringBuilder Json { get; } = new();
            public StringBuilder Thinking { get; } = new(String(block, "thinking"));
            public StringBuilder Signature { get; } = new(String(block, "signature"));
        }

        static JsonNode OutputSchema(JsonElement schema)
        {
            var node = JsonNode.Parse(schema.GetRawText())!;
            Sanitize(node);
            return node;
        }

        static void Sanitize(JsonNode node)
        {
            if (node is not JsonObject schema) return;
            schema.Remove("$schema");
            if (schema["type"] is JsonArray types)
            {
                var copy = schema.DeepClone().AsObject();
                copy.Remove("type");
                var branches = types.Select(t =>
                {
                    var branch = t!.GetValue<string>() == "null" ? new JsonObject() : copy.DeepClone().AsObject();
                    branch["type"] = t.DeepClone();
                    return (JsonNode)branch;
                }).ToArray();
                schema.Clear();
                schema["anyOf"] = new JsonArray(branches);
            }
            if (schema["properties"] is JsonObject properties)
            {
                schema["additionalProperties"] = false;
                foreach (var property in properties) if (property.Value is { } value) Sanitize(value);
            }
            foreach (var keyword in new[] { "$defs", "definitions" })
                if (schema[keyword] is JsonObject definitions)
                    foreach (var definition in definitions) if (definition.Value is { } value) Sanitize(value);
            foreach (var keyword in new[] { "anyOf", "oneOf", "allOf" })
                if (schema[keyword] is JsonArray alternatives)
                    foreach (var alternative in alternatives) if (alternative is not null) Sanitize(alternative);
            if (schema["items"] is { } items) Sanitize(items);
            foreach (var keyword in new[] { "minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum", "multipleOf", "minLength", "maxLength", "pattern", "maxItems" })
                if (schema.Remove(keyword, out var constraint))
                    schema["description"] = $"{schema["description"]?.GetValue<string>()} {keyword}: {constraint?.ToJsonString()}.".Trim();
            if (schema["format"]?.GetValue<string>() is "int32" or "int64" or "float" or "double") schema.Remove("format");
        }
    }
}
