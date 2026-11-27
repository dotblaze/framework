using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace DotBlaze.ArtificialIntelligence;

/// <summary>A native HTTP gateway for Gemini's generateContent and streamGenerateContent APIs.</summary>
public sealed class GeminiGateway(IHttpClientFactory http) : IAiGateway
{
    public IChatClient CreateChatClient(string provider, IConfigurationSection configuration, string? model = null) =>
        new Client(http, provider, configuration, model);

    sealed class Client(IHttpClientFactory http, string provider, IConfigurationSection config, string? model)
        : HttpChatClient(http, provider, config, "gemini", "gemini-2.5-flash", model)
    {
        const string SignatureKey = "dotblaze.gemini.thoughtSignature";
        const string CallIdKey = "dotblaze.gemini.callId";

        protected override HttpRequestMessage Request(IReadOnlyList<ChatMessage> messages, ChatOptions options, bool stream)
        {
            if (options.AllowMultipleToolCalls == false)
                throw new NotSupportedException("Gemini cannot restrict a model response to one tool call. Agent tool execution is sequential.");
            if (options.Reasoning is not null)
                throw new NotSupportedException("Explicit reasoning configuration is not supported by the Gemini gateway.");
            var calls = messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().ToDictionary(c => c.CallId);
            var contents = new JsonArray();
            foreach (var message in messages.Where(m => !IsSystem(m)))
            {
                if (message.Role != ChatRole.Assistant && message.Role != ChatRole.User && message.Role != ChatRole.Tool)
                    throw new NotSupportedException($"Unsupported chat role '{message.Role}'.");
                AddMessage(contents, message.Role == ChatRole.Assistant ? "model" : "user", "parts",
                    new JsonArray(message.Contents.Select(c => Part(c, calls)).ToArray()));
            }
            var body = new JsonObject { ["contents"] = contents };
            var system = SystemText(messages, options);
            if (system.Count > 0) body["systemInstruction"] = new JsonObject { ["parts"] = system };
            var generation = new JsonObject();
            if (options.MaxOutputTokens is { } max) generation["maxOutputTokens"] = max;
            if (options.Temperature is { } temperature) generation["temperature"] = temperature;
            if (options.TopP is { } topP) generation["topP"] = topP;
            if (options.TopK is { } topK) generation["topK"] = topK;
            if (options.Seed is { } seed) generation["seed"] = seed;
            if (options.FrequencyPenalty is { } frequency) generation["frequencyPenalty"] = frequency;
            if (options.PresencePenalty is { } presence) generation["presencePenalty"] = presence;
            if (options.StopSequences?.Count > 0) generation["stopSequences"] = Node(options.StopSequences);
            if (options.ResponseFormat is ChatResponseFormatJson json)
            {
                generation["responseMimeType"] = "application/json";
                if (json.Schema is { } schema) generation["responseJsonSchema"] = Node(schema);
            }
            if (generation.Count > 0) body["generationConfig"] = generation;
            if (options.Tools?.Count > 0)
            {
                body["tools"] = new JsonArray(new JsonObject
                {
                    ["functionDeclarations"] = new JsonArray(Functions(options).Select(t => (JsonNode)new JsonObject
                    {
                        ["name"] = t.Name, ["description"] = t.Description, ["parametersJsonSchema"] = Node(t.JsonSchema),
                    }).ToArray()),
                });
                var mode = options.ToolMode switch
                {
                    NoneChatToolMode => new JsonObject { ["mode"] = "NONE" },
                    RequiredChatToolMode { RequiredFunctionName: { } name } => new JsonObject { ["mode"] = "ANY", ["allowedFunctionNames"] = new JsonArray(name) },
                    RequiredChatToolMode => new JsonObject { ["mode"] = "ANY" },
                    _ => new JsonObject { ["mode"] = "AUTO" },
                };
                body["toolConfig"] = new JsonObject { ["functionCallingConfig"] = mode };
            }
            var model = options.ModelId!;
            if (model.StartsWith("models/", StringComparison.Ordinal)) model = model["models/".Length..];
            if (string.IsNullOrWhiteSpace(model) || model.Contains('/') || model is "." or "..")
                throw new ArgumentException("Specify a Gemini model ID, optionally prefixed with 'models/'.");
            var request = Post("models/" + Uri.EscapeDataString(model) + (stream ? ":streamGenerateContent?alt=sse" : ":generateContent"), body);
            request.Headers.Add("x-goog-api-key", Key);
            return request;
        }

        static JsonNode Part(AIContent content, IReadOnlyDictionary<string, FunctionCallContent> calls)
        {
            JsonObject part;
            switch (content)
            {
                case TextContent text:
                    part = new() { ["text"] = text.Text };
                    break;
                case TextReasoningContent reasoning:
                    part = new() { ["text"] = reasoning.Text, ["thought"] = true };
                    break;
                case FunctionCallContent call:
                    var function = new JsonObject { ["name"] = call.Name, ["args"] = Node(call.Arguments ?? new Dictionary<string, object?>()) };
                    if (Metadata(call, CallIdKey) is { } callId) function["id"] = callId;
                    part = new() { ["functionCall"] = function };
                    break;
                case FunctionResultContent result:
                    if (!calls.TryGetValue(result.CallId, out var original))
                        throw new ArgumentException($"No function call matches result '{result.CallId}'.");
                    var value = Node(result.Result);
                    var response = new JsonObject
                    {
                        ["name"] = original.Name,
                        ["response"] = result.Exception is not null ? new JsonObject { ["error"] = "The tool call failed." }
                            : value is JsonObject ? value : new JsonObject { ["result"] = value },
                    };
                    if (Metadata(original, CallIdKey) is { } resultId) response["id"] = resultId;
                    part = new() { ["functionResponse"] = response };
                    break;
                case DataContent data:
                    part = new() { ["inlineData"] = new JsonObject { ["mimeType"] = data.MediaType, ["data"] = Convert.ToBase64String(data.Data.Span) } };
                    break;
                case UriContent uri:
                    part = new() { ["fileData"] = new JsonObject { ["mimeType"] = uri.MediaType, ["fileUri"] = uri.Uri.ToString() } };
                    break;
                default:
                    throw new NotSupportedException($"Gemini does not support this content: {content.GetType().Name}.");
            }
            // Gemini validates these opaque signatures on subsequent tool steps and stored conversation turns.
            if (Metadata(content, SignatureKey) is { } signature) part["thoughtSignature"] = signature;
            return part;
        }

        static string? Metadata(AIContent content, string key) =>
            content.AdditionalProperties?.TryGetValue(key, out var value) == true
                ? value is JsonElement element ? element.GetString() : value as string
                : null;

        static AIContent Content(JsonElement part)
        {
            AIContent content;
            if (part.TryGetProperty("functionCall", out var call))
            {
                var id = String(call, "id");
                content = new FunctionCallContent(id ?? Guid.NewGuid().ToString("N"), call.GetProperty("name").GetString()!,
                    call.TryGetProperty("args", out var args) ? Arguments(args) : new());
                if (id is not null) content.AdditionalProperties = new() { [CallIdKey] = id };
            }
            else if (part.TryGetProperty("text", out var text))
                content = part.TryGetProperty("thought", out var thought) && thought.GetBoolean()
                    ? new TextReasoningContent(text.GetString()) : new TextContent(text.GetString());
            else if (part.TryGetProperty("inlineData", out var data))
                content = new DataContent(Convert.FromBase64String(data.GetProperty("data").GetString()!), data.GetProperty("mimeType").GetString()!);
            else if (part.TryGetProperty("thoughtSignature", out _))
                content = new TextReasoningContent("");
            else throw new NotSupportedException("Gemini returned an unsupported content part.");
            if (String(part, "thoughtSignature") is { } signature)
            {
                content.AdditionalProperties ??= new();
                content.AdditionalProperties[SignatureKey] = signature;
            }
            return content;
        }

        static JsonElement? Candidate(JsonElement response)
        {
            if (response.TryGetProperty("promptFeedback", out var feedback) && String(feedback, "blockReason") is { } blocked && blocked != "BLOCK_REASON_UNSPECIFIED")
                throw new InvalidOperationException($"Gemini blocked the prompt: {blocked}.");
            if (!response.TryGetProperty("candidates", out var candidates) || candidates.GetArrayLength() == 0) return null;
            var candidate = candidates[0];
            if (String(candidate, "finishReason") is { } reason && reason is not ("STOP" or "MAX_TOKENS"))
                throw new InvalidOperationException($"Gemini stopped generation: {reason}.");
            return candidate;
        }

        static List<AIContent> Contents(JsonElement candidate) =>
            candidate.TryGetProperty("content", out var content) && content.TryGetProperty("parts", out var parts)
                ? parts.EnumerateArray().Select(Content).ToList() : [];

        protected override ChatResponse ParseResponse(JsonElement response)
        {
            var candidate = Candidate(response) ?? throw new JsonException("Gemini returned no candidate.");
            var contents = Contents(candidate);
            return new(new ChatMessage(ChatRole.Assistant, contents) { MessageId = String(response, "responseId") ?? Guid.NewGuid().ToString("N") })
            {
                ResponseId = String(response, "responseId"), ModelId = String(response, "modelVersion"),
                FinishReason = Finish(candidate.GetProperty("finishReason").GetString(), contents.OfType<FunctionCallContent>().Any()),
                Usage = response.TryGetProperty("usageMetadata", out var usage) ? Usage(usage) : null,
                RawRepresentation = response.Clone(),
            };
        }

        protected override async IAsyncEnumerable<ChatResponseUpdate> ParseStream(Stream stream, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var messageId = Guid.NewGuid().ToString("N");
            string? responseId = null, model = null, reason = null;
            UsageDetails? usage = null;
            var calledTools = false;
            await foreach (var data in Events(stream, cancellationToken))
            {
                responseId = String(data, "responseId") ?? responseId;
                model = String(data, "modelVersion") ?? model;
                var candidate = Candidate(data);
                if (candidate is { } value)
                {
                    var contents = Contents(value);
                    calledTools |= contents.OfType<FunctionCallContent>().Any();
                    reason = String(value, "finishReason") ?? reason;
                    if (contents.Count > 0) yield return Update(contents, messageId, responseId, model);
                }
                if (data.TryGetProperty("usageMetadata", out var counts)) usage = Usage(counts);
            }
            if (reason is null) throw new InvalidDataException("The Gemini stream ended without a finish reason.");
            var final = Update(usage is null ? [] : [new UsageContent(usage)], messageId, responseId, model);
            final.FinishReason = Finish(reason, calledTools);
            yield return final;
        }

        ChatResponseUpdate Update(IList<AIContent> contents, string messageId, string? responseId, string? model) => new(ChatRole.Assistant, contents)
        {
            MessageId = messageId, ResponseId = responseId, ModelId = model,
        };

        static ChatFinishReason Finish(string? reason, bool tools) => reason switch
        {
            "MAX_TOKENS" => ChatFinishReason.Length,
            "STOP" => tools ? ChatFinishReason.ToolCalls : ChatFinishReason.Stop,
            _ => throw new JsonException("Gemini did not return a supported finish reason."),
        };

        static UsageDetails Usage(JsonElement counts)
        {
            var output = Count(counts, "candidatesTokenCount");
            var reasoning = Count(counts, "thoughtsTokenCount");
            return new()
            {
                InputTokenCount = Count(counts, "promptTokenCount"),
                OutputTokenCount = output is null && reasoning is null ? null : (output ?? 0) + (reasoning ?? 0),
                TotalTokenCount = Count(counts, "totalTokenCount"),
                CachedInputTokenCount = Count(counts, "cachedContentTokenCount"),
                ReasoningTokenCount = reasoning,
            };
        }
    }
}
