using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.AI;

namespace DotBlaze.ArtificialIntelligence;

public static class AgentStreaming
{
    public static AiStreamResult UsingVercelDataProtocol(this IAsyncEnumerable<ChatResponseUpdate> stream, string? messageId = null) =>
        new(stream, true, messageId, null, null);

    public static AiStreamResult UsingAgentUserInteractionProtocol(this IAsyncEnumerable<ChatResponseUpdate> stream, string? threadId = null, string? runId = null) =>
        new(stream, false, null, threadId, runId);
}

/// <summary>An SSE response usable from minimal APIs and MVC controllers.</summary>
public sealed class AiStreamResult : IResult, IActionResult
{
    readonly IAsyncEnumerable<ChatResponseUpdate> stream;
    readonly bool vercel;
    readonly string messageId, threadId, runId;

    internal AiStreamResult(IAsyncEnumerable<ChatResponseUpdate> stream, bool vercel, string? messageId, string? threadId, string? runId)
    {
        this.stream = stream;
        this.vercel = vercel;
        this.messageId = messageId ?? Guid.NewGuid().ToString("N");
        this.threadId = threadId ?? Guid.NewGuid().ToString("N");
        this.runId = runId ?? Guid.NewGuid().ToString("N");
    }

    public Task ExecuteResultAsync(ActionContext context) => ExecuteAsync(context.HttpContext);

    public async Task ExecuteAsync(HttpContext context)
    {
        var response = context.Response;
        var token = context.RequestAborted;
        response.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache";
        response.Headers["X-Accel-Buffering"] = "no";
        if (vercel) response.Headers["x-vercel-ai-ui-message-stream"] = "v1";
        var blocks = new Dictionary<(string Source, bool Reasoning), string>();
        var stepOpen = false;
        var step = 0;

        async Task Send(object value)
        {
            await response.WriteAsync("data: " + JsonSerializer.Serialize(value, Agent.Json) + "\n\n", token);
            await response.Body.FlushAsync(token);
        }
        async Task EndBlocks()
        {
            foreach (var (key, id) in blocks)
            {
                if (vercel) await Send(new { type = key.Reasoning ? "reasoning-end" : "text-end", id });
                else
                {
                    await Send(new { type = key.Reasoning ? "REASONING_MESSAGE_END" : "TEXT_MESSAGE_END", messageId = id });
                    if (key.Reasoning) await Send(new { type = "REASONING_END", messageId = id });
                }
            }
            blocks.Clear();
        }
        async Task EndStep()
        {
            if (!stepOpen) return;
            await EndBlocks();
            if (vercel) await Send(new { type = "finish-step" });
            else await Send(new { type = "STEP_FINISHED", stepName = "model-" + step });
            stepOpen = false;
        }
        async Task Text(string? text, string source, bool reasoning)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (!blocks.TryGetValue((source, reasoning), out var id))
            {
                id = Guid.NewGuid().ToString("N");
                blocks[(source, reasoning)] = id;
                if (vercel) await Send(new { type = reasoning ? "reasoning-start" : "text-start", id });
                else
                {
                    if (reasoning) await Send(new { type = "REASONING_START", messageId = id });
                    await Send(new { type = reasoning ? "REASONING_MESSAGE_START" : "TEXT_MESSAGE_START", messageId = id, role = reasoning ? "reasoning" : "assistant" });
                }
            }
            if (vercel) await Send(new { type = reasoning ? "reasoning-delta" : "text-delta", id, delta = text });
            else await Send(new { type = reasoning ? "REASONING_MESSAGE_CONTENT" : "TEXT_MESSAGE_CONTENT", messageId = id, delta = text });
        }
        async Task Call(string id, string name, object? arguments, bool hosted)
        {
            await EndBlocks();
            if (vercel) await Send(new { type = "tool-input-available", toolCallId = id, toolName = name, input = arguments ?? new { }, providerExecuted = hosted });
            else
            {
                await Send(new { type = "TOOL_CALL_START", toolCallId = id, toolCallName = name });
                await Send(new { type = "TOOL_CALL_ARGS", toolCallId = id, delta = JsonSerializer.Serialize(arguments ?? new { }, Agent.Json) });
                await Send(new { type = "TOOL_CALL_END", toolCallId = id });
            }
        }
        async Task Result(string id, object? output, bool error = false)
        {
            if (vercel)
            {
                if (error) await Send(new { type = "tool-output-error", toolCallId = id, errorText = "The tool call failed." });
                else await Send(new { type = "tool-output-available", toolCallId = id, output });
            }
            else await Send(new
            {
                type = "TOOL_CALL_RESULT", messageId = Guid.NewGuid().ToString("N"), toolCallId = id,
                content = error ? "The tool call failed." : JsonSerializer.Serialize(output, Agent.Json), role = "tool",
            });
        }
        async Task Data(string name, object? data)
        {
            if (vercel) await Send(new { type = "data-" + name, data, transient = true });
            else await Send(new { type = "CUSTOM", name = "ai." + name, value = data });
        }

        if (vercel) await Send(new { type = "start", messageId });
        else await Send(new { type = "RUN_STARTED", threadId, runId });
        try
        {
            await foreach (var update in stream.WithCancellation(token))
            {
                if (!stepOpen && update.Role != ChatRole.Tool)
                {
                    stepOpen = true;
                    step++;
                    if (vercel) await Send(new { type = "start-step" });
                    else await Send(new { type = "STEP_STARTED", stepName = "model-" + step });
                }
                foreach (var content in update.Contents)
                {
                    switch (content)
                    {
                        case AIContent metadata when ProviderTools.IsMetadata(metadata): break;
                        case TextContent text: await Text(text.Text, update.MessageId ?? messageId, false); break;
                        case TextReasoningContent reasoning: await Text(reasoning.Text, update.MessageId ?? messageId, true); break;
                        case FunctionCallContent call: await Call(call.CallId, call.Name, call.Arguments, false); break;
                        case FunctionResultContent result: await Result(result.CallId, result.Exception is null ? result.Result : null, result.Exception is not null); break;
                        case ToolCallContent call:
                            var name = content.AdditionalProperties?.TryGetValue("dotblaze.tool.name", out var toolName) == true
                                ? toolName?.ToString() ?? "provider_tool" : "provider_tool";
                            var raw = ProviderData(content);
                            await Call(call.CallId, name, raw, true);
                            if (raw is { } item && item.TryGetProperty("status", out var status) && status.GetString() == "completed")
                                await Result(call.CallId, raw);
                            break;
                        case ToolResultContent result: await Result(result.CallId, ProviderData(content)); break;
                        case UsageContent usage: await Data("usage", usage.Details); break;
                        case DataContent data when vercel: await Send(new { type = "file", url = data.Uri, mediaType = data.MediaType }); break;
                        case UriContent uri when vercel: await Send(new { type = "file", url = uri.Uri.ToString(), mediaType = uri.MediaType }); break;
                        default: await Data("content", JsonSerializer.SerializeToElement(content, Agent.Json)); break;
                    }
                    if (content.AdditionalProperties?.TryGetValue("dotblaze.citations", out var citations) == true)
                        await Data("citations", citations);
                }
                if (update.FinishReason is not null) await EndStep();
            }
            await EndStep();
            if (vercel) await Send(new { type = "finish" });
            else await Send(new { type = "RUN_FINISHED", threadId, runId });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (OperationCanceledException)
        {
            if (vercel) await Send(new { type = "abort", reason = "AI generation was cancelled." });
            else await Send(new { type = "RUN_ERROR", message = "AI generation was cancelled.", code = "cancelled" });
        }
        catch (Exception)
        {
            if (vercel) await Send(new { type = "error", errorText = "AI generation failed." });
            else await Send(new { type = "RUN_ERROR", message = "AI generation failed." });
        }
        if (vercel)
        {
            await response.WriteAsync("data: [DONE]\n\n", token);
            await response.Body.FlushAsync(token);
        }
    }

    static JsonElement? ProviderData(AIContent content)
    {
        var value = content.AdditionalProperties?.FirstOrDefault(p => p.Key.StartsWith("dotblaze.provider.", StringComparison.Ordinal)).Value;
        return value is null ? null : JsonSerializer.SerializeToElement(value, Agent.Json);
    }
}
