using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace DotBlaze.ArtificialIntelligence;

/// <summary>
/// An HTTP gateway for endpoints implementing the Chat Completions protocol. It also serves the built-in presets
/// (azure, xai, groq, mistral, deepseek, openrouter, ollama), selected by the provider's driver.
/// </summary>
public sealed class OpenAiCompatibleGateway(IHttpClientFactory http) : IAiGateway
{
    public IChatClient CreateChatClient(string provider, IConfigurationSection configuration, string? model = null)
    {
        var driver = AiProviders.Find(configuration["driver"] ?? provider) is { Protocol: "chat-completions" } preset
            ? preset : AiProviders.Find("openai-compatible")!;
        return new Client(http, provider, configuration, model, driver);
    }

    sealed class Client(IHttpClientFactory http, string provider, IConfigurationSection config, string? model, AiDriver driver)
        : HttpChatClient(http, provider, config, driver.Name, driver.Models.GetValueOrDefault("text"), model, driver.RequiresKey)
    {
        protected override HttpRequestMessage Request(IReadOnlyList<ChatMessage> messages, ChatOptions options, bool stream)
        {
            if (options.Reasoning?.Output is not null)
                throw new NotSupportedException("Chat Completions does not support configuring reasoning output.");
            var history = new JsonArray();
            if (!string.IsNullOrEmpty(options.Instructions))
                history.Add(new JsonObject { ["role"] = "system", ["content"] = options.Instructions });
            foreach (var message in messages) MapMessage(history, message);
            var body = new JsonObject { ["model"] = options.ModelId, ["messages"] = history, ["stream"] = stream };
            if (stream) body["stream_options"] = new JsonObject { ["include_usage"] = true };
            if (options.MaxOutputTokens is { } max) body["max_tokens"] = max;
            if (options.Temperature is { } temperature) body["temperature"] = temperature;
            if (options.TopP is { } topP) body["top_p"] = topP;
            if (options.TopK is { } topK) body["top_k"] = topK;
            if (options.Seed is { } seed) body["seed"] = seed;
            if (options.FrequencyPenalty is { } frequency) body["frequency_penalty"] = frequency;
            if (options.PresencePenalty is { } presence) body["presence_penalty"] = presence;
            if (options.StopSequences?.Count > 0) body["stop"] = Node(options.StopSequences);
            if (options.Reasoning?.Effort is { } effort)
                body["reasoning_effort"] = effort == ReasoningEffort.ExtraHigh ? "xhigh" : effort.ToString().ToLowerInvariant();
            if (options.Tools?.Count > 0)
            {
                body["tools"] = new JsonArray(Functions(options).Select(t => (JsonNode)new JsonObject
                {
                    ["type"] = "function",
                    ["function"] = new JsonObject { ["name"] = t.Name, ["description"] = t.Description, ["parameters"] = Node(t.JsonSchema) },
                }).ToArray());
                body["tool_choice"] = options.ToolMode switch
                {
                    NoneChatToolMode => JsonValue.Create("none"),
                    RequiredChatToolMode { RequiredFunctionName: { } name } =>
                        new JsonObject { ["type"] = "function", ["function"] = new JsonObject { ["name"] = name } },
                    RequiredChatToolMode => JsonValue.Create("required"),
                    _ => JsonValue.Create("auto"),
                };
                if (options.AllowMultipleToolCalls is { } multiple) body["parallel_tool_calls"] = multiple;
            }
            if (options.ResponseFormat is ChatResponseFormatJson json)
            {
                body["response_format"] = json.Schema is { } schema
                    ? new JsonObject
                    {
                        ["type"] = "json_schema",
                        ["json_schema"] = new JsonObject
                        {
                            ["name"] = json.SchemaName ?? "response",
                            ["schema"] = Node(AIJsonUtilities.TransformSchema(schema, new AIJsonSchemaTransformOptions
                            {
                                ConvertBooleanSchemas = true, DisallowAdditionalProperties = true,
                                RequireAllProperties = true, MoveDefaultKeywordToDescription = true,
                            })),
                            ["strict"] = true,
                        },
                    }
                    : new JsonObject { ["type"] = "json_object" };
            }
            var request = Post("chat/completions", body);
            AiProviders.Authorize(request, driver, Key);
            return request;
        }

        void MapMessage(JsonArray messages, ChatMessage message)
        {
            if (message.Role == ChatRole.Tool)
            {
                foreach (var content in message.Contents)
                {
                    if (content is not FunctionResultContent result)
                        throw new NotSupportedException("Tool messages must contain FunctionResultContent with a call ID.");
                    messages.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = result.CallId, ["content"] = ResultText(result) });
                }
                return;
            }
            if (!IsSystem(message) && message.Role != ChatRole.User && message.Role != ChatRole.Assistant)
                throw new NotSupportedException($"Unsupported chat role '{message.Role}'.");
            var parts = new JsonArray();
            var calls = new JsonArray();
            var reasoning = new StringBuilder();
            foreach (var content in message.Contents)
            {
                if (ProviderTools.IsMetadata(content)) continue;
                if (content is FunctionCallContent call)
                {
                    if (message.Role != ChatRole.Assistant) throw new ArgumentException("Function calls belong to assistant messages.");
                    calls.Add(new JsonObject
                    {
                        ["id"] = call.CallId, ["type"] = "function",
                        ["function"] = new JsonObject { ["name"] = call.Name, ["arguments"] = JsonSerializer.Serialize(call.Arguments ?? new Dictionary<string, object?>()) },
                    });
                }
                else if (content is TextReasoningContent thought) reasoning.Append(thought.Text);
                else parts.Add(Part(content));
            }
            var mapped = new JsonObject { ["role"] = message.Role.Value };
            if (message.AuthorName is { } name) mapped["name"] = name;
            mapped["content"] = parts.Count == 0 ? null
                : parts.All(p => p!["type"]!.GetValue<string>() == "text") ? JsonValue.Create(string.Concat(parts.Select(p => p!["text"]!.GetValue<string>())))
                : parts;
            if (calls.Count > 0) mapped["tool_calls"] = calls;
            if (reasoning.Length > 0) mapped["reasoning_content"] = reasoning.ToString();
            messages.Add(mapped);
        }

        static JsonNode Part(AIContent content) => content switch
        {
            TextContent text => new JsonObject { ["type"] = "text", ["text"] = text.Text },
            DataContent data when data.HasTopLevelMediaType("image") =>
                new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = data.Uri } },
            UriContent uri when uri.HasTopLevelMediaType("image") =>
                new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = uri.Uri.ToString() } },
            DataContent data when data.MediaType is "audio/wav" or "audio/mpeg" or "audio/mp3" =>
                new JsonObject
                {
                    ["type"] = "input_audio",
                    ["input_audio"] = new JsonObject { ["data"] = Convert.ToBase64String(data.Data.Span), ["format"] = data.MediaType == "audio/wav" ? "wav" : "mp3" },
                },
            DataContent data when !data.HasTopLevelMediaType("audio") =>
                new JsonObject
                {
                    ["type"] = "file",
                    ["file"] = new JsonObject { ["filename"] = data.Name ?? "document.pdf", ["file_data"] = data.Uri },
                },
            HostedFileContent file => new JsonObject { ["type"] = "file", ["file"] = new JsonObject { ["file_id"] = file.FileId } },
            _ => throw new NotSupportedException($"OpenAI does not support this content: {content.GetType().Name}."),
        };

        protected override ChatResponse ParseResponse(JsonElement response)
        {
            var choices = response.GetProperty("choices");
            if (choices.GetArrayLength() == 0) throw new JsonException("OpenAI returned no choices.");
            var choice = choices[0];
            var message = choice.GetProperty("message");
            var contents = Text(message);
            if (message.TryGetProperty("tool_calls", out var calls))
            {
                foreach (var call in calls.EnumerateArray())
                {
                    if (String(call, "type") != "function") throw new NotSupportedException("Only function tool calls are supported.");
                    var function = call.GetProperty("function");
                    using var arguments = JsonDocument.Parse(function.GetProperty("arguments").GetString()!);
                    contents.Add(new FunctionCallContent(call.GetProperty("id").GetString()!, function.GetProperty("name").GetString()!, Arguments(arguments.RootElement)));
                }
            }
            if (message.TryGetProperty("function_call", out var legacy) && legacy.ValueKind != JsonValueKind.Null)
                throw new NotSupportedException("Legacy function_call responses are not supported. Use an endpoint implementing tool_calls.");
            return new(new ChatMessage(ChatRole.Assistant, contents) { MessageId = String(response, "id") })
            {
                ResponseId = String(response, "id"), ModelId = String(response, "model"),
                CreatedAt = Count(response, "created") is { } created ? DateTimeOffset.FromUnixTimeSeconds(created) : null,
                FinishReason = Finish(choice.GetProperty("finish_reason").GetString()),
                Usage = response.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object ? Usage(usage) : null,
                RawRepresentation = response.Clone(),
            };
        }

        static List<AIContent> Text(JsonElement message)
        {
            var result = new List<AIContent>();
            if ((String(message, "reasoning_content") ?? String(message, "reasoning")) is { } reasoning)
                result.Add(new TextReasoningContent(reasoning));
            if (message.TryGetProperty("content", out var content) && content.ValueKind != JsonValueKind.Null)
            {
                if (content.ValueKind == JsonValueKind.String) result.Add(new TextContent(content.GetString()));
                else if (content.ValueKind == JsonValueKind.Array)
                {
                    foreach (var part in content.EnumerateArray())
                    {
                        if (String(part, "type") != "text") throw new NotSupportedException("Unsupported OpenAI response content part.");
                        result.Add(new TextContent(part.GetProperty("text").GetString()));
                    }
                }
                else throw new JsonException("OpenAI content must be text or an array of parts.");
            }
            if (String(message, "refusal") is { Length: > 0 } refusal) result.Add(new TextContent(refusal));
            return result;
        }

        protected override async IAsyncEnumerable<ChatResponseUpdate> ParseStream(Stream stream, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var calls = new SortedDictionary<int, PendingCall>();
            string? id = null, model = null, reason = null;
            UsageDetails? usage = null;
            await foreach (var data in Events(stream, cancellationToken))
            {
                id = String(data, "id") ?? id;
                model = String(data, "model") ?? model;
                foreach (var choice in data.GetProperty("choices").EnumerateArray())
                {
                    if (choice.TryGetProperty("index", out var index) && index.GetInt32() != 0) continue;
                    reason = String(choice, "finish_reason") ?? reason;
                    if (!choice.TryGetProperty("delta", out var delta)) continue;
                    var text = Text(delta);
                    if (text.Count > 0) yield return Update(text, id, model);
                    if (delta.TryGetProperty("tool_calls", out var toolCalls))
                    {
                        foreach (var call in toolCalls.EnumerateArray())
                        {
                            var position = call.GetProperty("index").GetInt32();
                            if (position < 0) throw new JsonException("A tool-call index cannot be negative.");
                            if (!calls.TryGetValue(position, out var pending)) calls.Add(position, pending = new());
                            if (String(call, "type") is { } type && type != "function") throw new NotSupportedException("Only function tool calls are supported.");
                            pending.Id.Append(String(call, "id"));
                            if (call.TryGetProperty("function", out var function))
                            {
                                pending.Name.Append(String(function, "name"));
                                pending.Arguments.Append(String(function, "arguments"));
                            }
                        }
                    }
                }
                if (data.TryGetProperty("usage", out var counts) && counts.ValueKind == JsonValueKind.Object) usage = Usage(counts);
            }
            if (reason is null) throw new InvalidDataException("The OpenAI stream ended without a finish reason.");
            var contents = new List<AIContent>();
            foreach (var call in calls.Values)
            {
                if (call.Id.Length == 0 || call.Name.Length == 0) throw new InvalidDataException("OpenAI returned an incomplete tool call.");
                using var arguments = JsonDocument.Parse(call.Arguments.ToString());
                contents.Add(new FunctionCallContent(call.Id.ToString(), call.Name.ToString(), Arguments(arguments.RootElement)));
            }
            if (usage is not null) contents.Add(new UsageContent(usage));
            var final = Update(contents, id, model);
            final.FinishReason = Finish(reason);
            yield return final;
        }

        static ChatResponseUpdate Update(IList<AIContent> contents, string? id, string? model) => new(ChatRole.Assistant, contents)
        {
            MessageId = id, ResponseId = id, ModelId = model,
        };

        static ChatFinishReason Finish(string? reason) => reason switch
        {
            "stop" => ChatFinishReason.Stop,
            "tool_calls" => ChatFinishReason.ToolCalls,
            "length" => ChatFinishReason.Length,
            null => throw new JsonException("OpenAI did not return a finish reason."),
            _ => new(reason),
        };

        static UsageDetails Usage(JsonElement counts) => new()
        {
            InputTokenCount = Count(counts, "prompt_tokens"), OutputTokenCount = Count(counts, "completion_tokens"),
            TotalTokenCount = Count(counts, "total_tokens"),
            CachedInputTokenCount = counts.TryGetProperty("prompt_tokens_details", out var input) && input.ValueKind == JsonValueKind.Object ? Count(input, "cached_tokens") : null,
            ReasoningTokenCount = counts.TryGetProperty("completion_tokens_details", out var output) && output.ValueKind == JsonValueKind.Object ? Count(output, "reasoning_tokens") : null,
        };

        sealed class PendingCall
        {
            public StringBuilder Id { get; } = new();
            public StringBuilder Name { get; } = new();
            public StringBuilder Arguments { get; } = new();
        }
    }
}
