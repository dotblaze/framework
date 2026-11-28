using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace DotBlaze.ArtificialIntelligence;

/// <summary>A native HTTP gateway for the OpenAI Responses API.</summary>
public sealed class OpenAiGateway(IHttpClientFactory http) : IAiGateway
{
    /// <summary>Boolean ChatOptions.AdditionalProperties key opting into provider storage and response-ID history.</summary>
    public const string StoreResponses = "dotblaze.openai.store";

    public IChatClient CreateChatClient(string provider, IConfigurationSection configuration, string? model = null) =>
        new Client(http, provider, configuration, model);

    sealed class Client(IHttpClientFactory http, string provider, IConfigurationSection config, string? model)
        : HttpChatClient(http, provider, config, "openai", "gpt-4.1-mini", model)
    {
        const string ReasoningId = "dotblaze.openai.responses.reasoningId";
        const string FunctionId = "dotblaze.openai.responses.functionId";

        static bool Store(ChatOptions options)
        {
            bool? store = null;
            if (options.AdditionalProperties?.TryGetValue(StoreResponses, out var value) == true)
                store = value is bool flag ? flag : value is JsonElement { ValueKind: JsonValueKind.True or JsonValueKind.False } json
                    ? json.GetBoolean() : throw new ArgumentException($"{StoreResponses} must be a boolean.");
            if (store == false && (options.AllowBackgroundResponses == true || options.ConversationId is not null || options.ContinuationToken is not null))
                throw new ArgumentException("Remote history and background responses require provider storage.");
            return store == true || options.AllowBackgroundResponses == true || options.ConversationId is not null;
        }

        // Creating a background job, a stored response or conversation items is not repeatable; polling and stream resumption are reads.
        protected override bool SideEffects(ChatOptions options) => options.ContinuationToken is null && Store(options);

        protected override void ValidateOptions(IReadOnlyList<ChatMessage> messages, ChatOptions options, bool stream)
        {
            if (options.RawRepresentationFactory is not null)
                throw new NotSupportedException("RawRepresentationFactory is not supported by this HTTP gateway.");
            _ = Store(options);
            if (options.ConversationId is { } id && !OpenAiContinuation.ValidId(id, "resp_") && !OpenAiContinuation.ValidId(id, "conv_"))
                throw new ArgumentException("OpenAI ConversationId must be a response ID (resp_...) or conversation ID (conv_...).");
            if (options.ContinuationToken is { } token)
            {
                if (messages.Count != 0 || options.ConversationId is not null || options.Instructions is not null
                    || options.Tools?.Count > 0 || options.ToolMode is not null || options.ResponseFormat is not null
                    || options.Temperature is not null || options.TopP is not null || options.TopK is not null
                    || options.MaxOutputTokens is not null || options.Seed is not null || options.Reasoning is not null
                    || options.FrequencyPenalty is not null || options.PresencePenalty is not null
                    || options.StopSequences?.Count > 0 || options.AllowMultipleToolCalls is not null)
                    throw new ArgumentException("Polling accepts a continuation token and no new messages, conversation ID, or generation options.");
                if (stream) _ = OpenAiContinuation.ReadStream(token, ContinuationIdentity(Provider));
                else _ = OpenAiContinuation.Read(token, ContinuationIdentity(Provider));
            }
        }

        protected override HttpRequestMessage Request(IReadOnlyList<ChatMessage> messages, ChatOptions options, bool stream)
        {
            if (options.ContinuationToken is { } token)
            {
                var state = stream ? OpenAiContinuation.ReadStream(token, ContinuationIdentity(Provider)) : null;
                var path = state is null ? "responses/" + OpenAiContinuation.Read(token, ContinuationIdentity(Provider))
                    : "responses/" + state.ResponseId + "?stream=true&starting_after=" + state.Sequence.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var poll = new HttpRequestMessage(HttpMethod.Get, path);
                poll.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Key);
                return poll;
            }
            if (options.TopK is not null || options.Seed is not null || options.FrequencyPenalty is not null
                || options.PresencePenalty is not null || options.StopSequences?.Count > 0)
                throw new NotSupportedException("OpenAI Responses does not support top-k, seed, frequency/presence penalties, or stop sequences.");
            var input = new JsonArray();
            foreach (var message in messages) MapMessage(input, message);
            var body = new JsonObject
            {
                ["model"] = options.ModelId, ["input"] = input, ["stream"] = stream,
                // Remote storage is opt-in; encrypted reasoning supports the default stateless tool-loop replay.
                ["store"] = Store(options), ["include"] = new JsonArray("reasoning.encrypted_content"),
            };
            if (options.AllowBackgroundResponses == true) body["background"] = true;
            if (options.ConversationId is { } historyId)
                body[historyId.StartsWith("conv_", StringComparison.Ordinal) ? "conversation" : "previous_response_id"] = historyId;
            if (!string.IsNullOrEmpty(options.Instructions)) body["instructions"] = options.Instructions;
            if (options.MaxOutputTokens is { } max) body["max_output_tokens"] = max;
            if (options.Temperature is { } temperature) body["temperature"] = temperature;
            if (options.TopP is { } topP) body["top_p"] = topP;
            if (options.Reasoning is { } reasoning)
            {
                var settings = new JsonObject();
                if (reasoning.Effort is { } effort)
                    settings["effort"] = effort == ReasoningEffort.ExtraHigh ? "xhigh" : effort.ToString().ToLowerInvariant();
                if (reasoning.Output is ReasoningOutput.Summary or ReasoningOutput.Full)
                    settings["summary"] = reasoning.Output == ReasoningOutput.Summary ? "concise" : "detailed";
                if (settings.Count > 0) body["reasoning"] = settings;
            }
            if (options.Tools?.Count > 0)
            {
                body["tools"] = new JsonArray(options.Tools.Select(t => (JsonNode)ProviderTools.OpenAi(t)).ToArray());
                body["tool_choice"] = options.ToolMode switch
                {
                    NoneChatToolMode => JsonValue.Create("none"),
                    RequiredChatToolMode { RequiredFunctionName: { } name } => new JsonObject { ["type"] = "function", ["name"] = name },
                    RequiredChatToolMode => JsonValue.Create("required"),
                    _ => JsonValue.Create("auto"),
                };
                if (options.AllowMultipleToolCalls is { } multiple) body["parallel_tool_calls"] = multiple;
            }
            if (options.ResponseFormat is ChatResponseFormatJson json)
            {
                var format = json.Schema is { } schema ? new JsonObject
                {
                    ["type"] = "json_schema", ["name"] = json.SchemaName ?? "response", ["strict"] = true,
                    ["schema"] = Node(AIJsonUtilities.TransformSchema(schema, new AIJsonSchemaTransformOptions
                    {
                        ConvertBooleanSchemas = true, DisallowAdditionalProperties = true,
                        RequireAllProperties = true, MoveDefaultKeywordToDescription = true,
                    })),
                } : new JsonObject { ["type"] = "json_object" };
                body["text"] = new JsonObject { ["format"] = format };
            }
            var request = Post("responses", body);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Key);
            return request;
        }

        static void MapMessage(JsonArray input, ChatMessage message)
        {
            if (!IsSystem(message) && message.Role != ChatRole.User && message.Role != ChatRole.Assistant && message.Role != ChatRole.Tool)
                throw new NotSupportedException($"Unsupported chat role '{message.Role}'.");
            var parts = new JsonArray();
            void Flush()
            {
                if (parts.Count == 0) return;
                input.Add(new JsonObject { ["role"] = message.Role.Value, ["content"] = parts });
                parts = new JsonArray();
            }
            foreach (var content in message.Contents)
            {
                if (ProviderTools.IsMetadata(content)) continue;
                if (ProviderTools.Replay(content, "openai") is { } hosted)
                {
                    Flush();
                    input.Add(hosted);
                    continue;
                }
                switch (content)
                {
                    case FunctionCallContent call:
                        if (message.Role != ChatRole.Assistant) throw new ArgumentException("Function calls belong to assistant messages.");
                        Flush();
                        var function = new JsonObject
                        {
                            ["type"] = "function_call", ["call_id"] = call.CallId, ["name"] = call.Name,
                            ["arguments"] = JsonSerializer.Serialize(call.Arguments ?? new Dictionary<string, object?>()),
                        };
                        if (Metadata(call, FunctionId) is { } functionId) function["id"] = functionId;
                        input.Add(function);
                        break;
                    case FunctionResultContent result:
                        if (message.Role != ChatRole.Tool) throw new ArgumentException("Function results belong to tool messages.");
                        Flush();
                        input.Add(new JsonObject { ["type"] = "function_call_output", ["call_id"] = result.CallId, ["output"] = ResultText(result) });
                        break;
                    case TextReasoningContent reasoning:
                        if (Metadata(reasoning, ReasoningId) is not { } reasoningId) break;
                        Flush();
                        var item = new JsonObject
                        {
                            ["type"] = "reasoning", ["id"] = reasoningId,
                            ["summary"] = string.IsNullOrEmpty(reasoning.Text) ? new JsonArray()
                                : new JsonArray(new JsonObject { ["type"] = "summary_text", ["text"] = reasoning.Text }),
                        };
                        if (reasoning.ProtectedData is not null) item["encrypted_content"] = reasoning.ProtectedData;
                        input.Add(item);
                        break;
                    default:
                        if (message.Role == ChatRole.Tool) throw new NotSupportedException("Tool messages must contain FunctionResultContent.");
                        parts.Add(message.Role == ChatRole.Assistant ? AssistantPart(content) : Part(content));
                        break;
                }
            }
            Flush();
        }

        // Responses input only accepts output_text (or refusal) content on assistant messages; input_* parts are rejected.
        static JsonNode AssistantPart(AIContent content) => content is TextContent text
            ? new JsonObject { ["type"] = "output_text", ["text"] = text.Text }
            : throw new NotSupportedException($"OpenAI Responses does not accept {content.GetType().Name} in assistant messages.");

        static JsonNode Part(AIContent content) => content switch
        {
            TextContent text => new JsonObject { ["type"] = "input_text", ["text"] = text.Text },
            DataContent data when data.HasTopLevelMediaType("image") =>
                new JsonObject { ["type"] = "input_image", ["image_url"] = data.Uri, ["detail"] = "auto" },
            UriContent uri when uri.HasTopLevelMediaType("image") =>
                new JsonObject { ["type"] = "input_image", ["image_url"] = uri.Uri.ToString(), ["detail"] = "auto" },
            HostedFileContent file when file.HasTopLevelMediaType("image") =>
                new JsonObject { ["type"] = "input_image", ["file_id"] = file.FileId, ["detail"] = "auto" },
            HostedFileContent file => new JsonObject { ["type"] = "input_file", ["file_id"] = file.FileId },
            DataContent data when !data.HasTopLevelMediaType("audio") =>
                new JsonObject { ["type"] = "input_file", ["filename"] = data.Name ?? "document.pdf", ["file_data"] = data.Uri },
            UriContent uri when !uri.HasTopLevelMediaType("audio") =>
                new JsonObject { ["type"] = "input_file", ["file_url"] = uri.Uri.ToString() },
            _ => throw new NotSupportedException($"OpenAI Responses does not support this input content: {content.GetType().Name}."),
        };

        static string? Metadata(AIContent content, string key) =>
            content.AdditionalProperties?.TryGetValue(key, out var value) == true
                ? value is JsonElement element ? element.GetString() : value as string : null;

        protected override ChatResponse ParseResponse(JsonElement response) => ReadResponse(response);

        protected override ChatResponse ParseResponse(JsonElement response, ChatOptions options)
        {
            var id = String(response, "id") ?? throw new InvalidDataException("OpenAI response has no ID.");
            if (options.ContinuationToken is { } token && id != OpenAiContinuation.Read(token, ContinuationIdentity(Provider)))
                throw new InvalidDataException("OpenAI polling returned a different response ID.");
            if (String(response, "status") is "queued" or "in_progress")
            {
                if (options.AllowBackgroundResponses != true && options.ContinuationToken is null)
                    throw new InvalidDataException("OpenAI returned a background response without explicit opt-in.");
                // Pending output may contain partial calls; expose no messages until the terminal response validates.
                return new ChatResponse([])
                {
                    ResponseId = id, ModelId = String(response, "model"), RawRepresentation = response.Clone(),
                    ContinuationToken = OpenAiContinuation.Create(id, ContinuationIdentity(Provider)),
                };
            }
            var result = ReadResponse(response);
            if (Store(options) || options.ContinuationToken is not null)
                result.ConversationId = ConversationId(response, options);
            return result;
        }

        static string ConversationId(JsonElement response, ChatOptions options)
        {
            var id = options.ConversationId?.StartsWith("conv_", StringComparison.Ordinal) == true ? options.ConversationId
                : response.TryGetProperty("conversation", out var conversation) && conversation.ValueKind == JsonValueKind.Object
                    ? String(conversation, "id") : null;
            id ??= String(response, "id");
            if (id is null || !OpenAiContinuation.ValidId(id, "resp_") && !OpenAiContinuation.ValidId(id, "conv_"))
                throw new InvalidDataException("OpenAI returned an invalid conversation or response ID.");
            return id;
        }

        protected override async IAsyncEnumerable<ChatResponseUpdate> ParseStream(Stream stream, ChatOptions options,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            if (options.AllowBackgroundResponses == true || options.ContinuationToken is not null)
            {
                await foreach (var update in BackgroundStream(stream, options, cancellationToken)) yield return update;
                yield break;
            }
            await foreach (var update in ParseStream(stream, cancellationToken))
            {
                if (Store(options) && update.FinishReason is not null)
                    update.ConversationId = options.ConversationId?.StartsWith("conv_", StringComparison.Ordinal) == true
                        ? options.ConversationId : update.ResponseId;
                yield return update;
            }
        }

        static ChatResponse ReadResponse(JsonElement response, HashSet<string>? sentItems = null,
            HashSet<(string Id, int Part)>? sentText = null, HashSet<string>? sentReasoning = null)
        {
            AiHttp.ThrowError(response);
            var output = response.GetProperty("output");
            if (output.ValueKind != JsonValueKind.Array) throw new JsonException("OpenAI Responses output must be an array.");
            var tools = output.EnumerateArray().Any(i => String(i, "type") == "function_call");
            var status = String(response, "status");
            ChatFinishReason finish;
            if (status == "completed") finish = tools ? ChatFinishReason.ToolCalls : ChatFinishReason.Stop;
            else if (status == "incomplete")
            {
                if (tools) throw new InvalidDataException("OpenAI returned an incomplete tool-call step.");
                finish = String(response.GetProperty("incomplete_details"), "reason") switch
                {
                    "max_output_tokens" => ChatFinishReason.Length,
                    "content_filter" => new ChatFinishReason("content_filter"),
                    _ => throw new InvalidDataException("OpenAI returned an incomplete response."),
                };
            }
            else throw new InvalidDataException($"OpenAI response did not complete (status: {status ?? "missing"}).");

            var messages = new List<ChatMessage>();
            foreach (var item in output.EnumerateArray())
            {
                if (sentItems?.Contains(item.GetProperty("id").GetString()!) == true) continue;
                messages.Add(ReadItem(item, sentText, sentReasoning));
            }
            return new(messages)
            {
                ResponseId = response.GetProperty("id").GetString(), ModelId = String(response, "model"), FinishReason = finish,
                CreatedAt = Count(response, "created_at") is { } created ? DateTimeOffset.FromUnixTimeSeconds(created) : null,
                Usage = response.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object ? Usage(usage) : null,
                RawRepresentation = response.Clone(),
            };
        }

        static ChatMessage ReadItem(JsonElement item, HashSet<(string Id, int Part)>? sentText = null, HashSet<string>? sentReasoning = null)
        {
            var id = item.GetProperty("id").GetString()!;
            var contents = new List<AIContent>();
            switch (item.GetProperty("type").GetString())
            {
                case "message":
                    if (String(item, "role") != "assistant") throw new JsonException("Expected an assistant output message.");
                    var parts = item.GetProperty("content");
                    for (var index = 0; index < parts.GetArrayLength(); index++)
                    {
                        var part = parts[index];
                        var text = String(part, "type") switch
                        {
                            "output_text" => part.GetProperty("text").GetString(),
                            "refusal" => part.GetProperty("refusal").GetString(),
                            _ => throw new NotSupportedException("Unsupported OpenAI Responses message content."),
                        };
                        if (sentText?.Contains((id, index)) != true) contents.Add(new TextContent(text));
                        if (part.TryGetProperty("annotations", out var annotations) && annotations.GetArrayLength() > 0)
                            contents.Add(ProviderTools.Citations(annotations));
                    }
                    break;
                case "function_call":
                    if (String(item, "status") is { } status && status != "completed")
                        throw new InvalidDataException("OpenAI returned an unfinished function call.");
                    using (var arguments = JsonDocument.Parse(item.GetProperty("arguments").GetString()!))
                        contents.Add(new FunctionCallContent(item.GetProperty("call_id").GetString()!, item.GetProperty("name").GetString()!, Arguments(arguments.RootElement))
                        {
                            AdditionalProperties = new() { [FunctionId] = id },
                        });
                    break;
                case "reasoning":
                    var summary = sentReasoning?.Contains(id) == true ? "" : string.Concat(item.GetProperty("summary").EnumerateArray().Select(p => p.GetProperty("text").GetString()));
                    contents.Add(new TextReasoningContent(summary)
                    {
                        ProtectedData = String(item, "encrypted_content"), AdditionalProperties = new() { [ReasoningId] = id },
                    });
                    break;
                case "web_search_call":
                case "file_search_call":
                case "code_interpreter_call":
                    contents.Add(ProviderTools.Content("openai", item.GetProperty("type").GetString()!, id, item));
                    break;
                default:
                    throw new NotSupportedException($"Unsupported OpenAI Responses output item '{String(item, "type")}'.");
            }
            return new(ChatRole.Assistant, contents) { MessageId = id };
        }

        protected override IAsyncEnumerable<ChatResponseUpdate> ParseStream(Stream stream, CancellationToken cancellationToken) =>
            StreamCore(stream, null, cancellationToken);

        IAsyncEnumerable<ChatResponseUpdate> BackgroundStream(Stream stream, ChatOptions options, CancellationToken token) =>
            StreamCore(stream, options.ContinuationToken is { } continuation
                ? OpenAiContinuation.ReadStream(continuation, ContinuationIdentity(Provider))
                : new OpenAiContinuation.StreamState { ConversationId = options.ConversationId?.StartsWith("conv_", StringComparison.Ordinal) == true ? options.ConversationId : null }, token);

        async IAsyncEnumerable<ChatResponseUpdate> StreamCore(Stream stream, OpenAiContinuation.StreamState? state,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            string? responseId = state?.ResponseId is { Length: > 0 } id ? id : null, model = state?.Model;
            var sentItems = state?.Items ?? new HashSet<string>();
            var sentText = state?.Text.Select(p => (p.Id, p.Index)).ToHashSet() ?? new HashSet<(string Id, int Part)>();
            var sentReasoning = state?.Reasoning ?? new HashSet<string>();
            var deferItems = state?.DeferItems ?? false;
            ChatResponseUpdate Checkpoint(ChatResponseUpdate update)
            {
                if (state is null) return update;
                if (responseId is null) throw new InvalidDataException("Background stream has no response ID.");
                state.ResponseId = responseId;
                state.Model = model;
                state.DeferItems = deferItems;
                state.Text = sentText.Select(p => new OpenAiContinuation.TextPart(p.Item1, p.Item2)).ToList();
                update.ContinuationToken = OpenAiContinuation.CreateStream(state, ContinuationIdentity(Provider));
                return update;
            }
            await foreach (var data in Events(stream, cancellationToken))
            {
                var emitted = false;
                if (state is not null)
                {
                    if (String(data, "type") == "response.keepalive") continue;
                    var sequence = Count(data, "sequence_number") ?? throw new InvalidDataException("Background event has no sequence number.");
                    if (sequence < 0) throw new InvalidDataException("Invalid background event sequence.");
                    if (sequence <= state.Sequence) continue;
                    state.Sequence = sequence;
                    if (data.TryGetProperty("response", out var remote) && remote.ValueKind == JsonValueKind.Object && String(remote, "id") is { } remoteId)
                    {
                        if (!OpenAiContinuation.ValidId(remoteId, "resp_") || responseId is not null && remoteId != responseId)
                            throw new InvalidDataException("Background stream returned a different or invalid response ID.");
                        responseId = remoteId;
                        model = String(remote, "model") ?? model;
                    }
                }
                switch (String(data, "type"))
                {
                    case "response.created":
                    case "response.in_progress":
                    case "response.queued":
                        var started = data.GetProperty("response");
                        responseId = String(started, "id") ?? responseId;
                        model = String(started, "model") ?? model;
                        break;
                    case "response.output_item.added":
                        if (String(data.GetProperty("item"), "type") == "function_call") deferItems = true;
                        break;
                    case "response.output_text.delta":
                    case "response.refusal.delta":
                        if (deferItems) break;
                        var textId = data.GetProperty("item_id").GetString()!;
                        sentText.Add((textId, data.GetProperty("content_index").GetInt32()));
                        emitted = true;
                        yield return Checkpoint(Update([new TextContent(data.GetProperty("delta").GetString())], textId, responseId, model));
                        break;
                    case "response.reasoning_summary_text.delta":
                        if (deferItems) break;
                        var reasoningId = data.GetProperty("item_id").GetString()!;
                        sentReasoning.Add(reasoningId);
                        emitted = true;
                        yield return Checkpoint(Update([new TextReasoningContent(data.GetProperty("delta").GetString())
                        {
                            AdditionalProperties = new() { [ReasoningId] = reasoningId },
                        }], reasoningId, responseId, model));
                        break;
                    case "response.output_item.done":
                        var item = data.GetProperty("item");
                        // Release calls only after the terminal response, including any later output items, is valid.
                        if (String(item, "type") == "function_call") deferItems = true;
                        if (deferItems) break;
                        var message = ReadItem(item, sentText, sentReasoning);
                        sentItems.Add(message.MessageId!);
                        emitted = true;
                        yield return Checkpoint(Update(message.Contents, message.MessageId, responseId, model));
                        break;
                    case "response.completed":
                    case "response.incomplete":
                    case "response.failed":
                    case "response.cancelled":
                        var response = ReadResponse(data.GetProperty("response"), sentItems, sentText, sentReasoning);
                        // Replay the terminal event after interruption, skipping items already delivered.
                        if (state is not null) state.Sequence--;
                        foreach (var result in response.Messages)
                        {
                            sentItems.Add(result.MessageId!);
                            yield return Checkpoint(Update(result.Contents, result.MessageId, response.ResponseId, response.ModelId));
                        }
                        var final = Update(response.Usage is null ? [] : [new UsageContent(response.Usage)], null, response.ResponseId, response.ModelId);
                        final.FinishReason = response.FinishReason;
                        final.CreatedAt = response.CreatedAt;
                        if (state is not null) final.ConversationId = state.ConversationId ?? response.ResponseId;
                        yield return final;
                        yield break;
                    case "response.content_part.added":
                    case "response.content_part.done":
                    case "response.output_text.done":
                    case "response.output_text.annotation.added":
                    case "response.refusal.done":
                    case "response.reasoning_summary_part.added":
                    case "response.reasoning_summary_part.done":
                    case "response.reasoning_summary_text.done":
                    case "response.function_call_arguments.delta":
                    case "response.function_call_arguments.done":
                        break;
                    default:
                        if (String(data, "type") is { } eventType && (eventType.StartsWith("response.web_search_call.", StringComparison.Ordinal)
                            || eventType.StartsWith("response.file_search_call.", StringComparison.Ordinal)
                            || eventType.StartsWith("response.code_interpreter_call.", StringComparison.Ordinal)))
                            break;
                        throw new NotSupportedException($"Unsupported OpenAI Responses stream event '{String(data, "type")}'.");
                }
                if (state is not null && !emitted) yield return Checkpoint(Update([], null, responseId, model));
            }
            throw new InvalidDataException("The OpenAI Responses stream ended before a terminal response.");
        }

        static ChatResponseUpdate Update(IList<AIContent> contents, string? messageId, string? responseId, string? model) => new(ChatRole.Assistant, contents)
        {
            MessageId = messageId, ResponseId = responseId, ModelId = model,
        };

        static UsageDetails Usage(JsonElement counts) => new()
        {
            InputTokenCount = Count(counts, "input_tokens"), OutputTokenCount = Count(counts, "output_tokens"),
            TotalTokenCount = Count(counts, "total_tokens"),
            CachedInputTokenCount = counts.TryGetProperty("input_tokens_details", out var input) && input.ValueKind == JsonValueKind.Object ? Count(input, "cached_tokens") : null,
            ReasoningTokenCount = counts.TryGetProperty("output_tokens_details", out var output) && output.ValueKind == JsonValueKind.Object ? Count(output, "reasoning_tokens") : null,
        };
    }
}
