using System.Text;
using System.Text.Json;
using DotBlaze.ArtificialIntelligence;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;

namespace DotBlaze.Tests;

public class AiStreamingFeaturesTest
{
    static (DefaultHttpContext Context, MemoryStream Body) Context()
    {
        var body = new MemoryStream();
        var context = new DefaultHttpContext();
        context.Response.Body = body;
        return (context, body);
    }
    static List<JsonElement> Events(MemoryStream body) => Encoding.UTF8.GetString(body.ToArray())
        .Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Select(line => line["data: ".Length..])
        .Where(value => value != "[DONE]").Select(value => JsonSerializer.Deserialize<JsonElement>(value)).ToList();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Frontend_protocols_stream_text_tools_and_terminal_events(bool vercel)
    {
        var fake = new AiFake().Respond(new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [new FunctionCallContent("call-1", "sum")])) { FinishReason = ChatFinishReason.ToolCalls, ResponseId = "step-1" })
            .Respond(new ChatResponse(new ChatMessage(ChatRole.Assistant, "42")) { FinishReason = ChatFinishReason.Stop, ResponseId = "step-2" });
        var stream = new Agent(fake).UsingTools(AIFunctionFactory.Create(() => 42, "sum")).Stream("sum");
        var result = vercel ? stream.UsingVercelDataProtocol("reply-1") : stream.UsingAgentUserInteractionProtocol("thread-1", "run-1");
        var (context, body) = Context();
        using (body)
        {
            await result.ExecuteAsync(context);
            Assert.Equal("text/event-stream", context.Response.ContentType);
            var events = Events(body);
            var types = events.Select(e => e.GetProperty("type").GetString()).ToArray();
            Assert.Equal(vercel ? "start" : "RUN_STARTED", types[0]);
            Assert.Equal(vercel ? "finish" : "RUN_FINISHED", types[^1]);
            Assert.Contains(vercel ? "tool-input-available" : "TOOL_CALL_START", types);
            Assert.Contains(vercel ? "tool-output-available" : "TOOL_CALL_RESULT", types);
            Assert.Contains(vercel ? "text-start" : "TEXT_MESSAGE_START", types);
            Assert.Contains(vercel ? "text-end" : "TEXT_MESSAGE_END", types);
            Assert.Equal("42", Assert.Single(events, e => e.GetProperty("type").GetString() == (vercel ? "text-delta" : "TEXT_MESSAGE_CONTENT"))
                .GetProperty("delta").GetString());
            if (vercel)
            {
                Assert.Equal("v1", context.Response.Headers["x-vercel-ai-ui-message-stream"]);
                Assert.EndsWith("data: [DONE]\n\n", Encoding.UTF8.GetString(body.ToArray()));
            }
            else
            {
                Assert.Equal("thread-1", events[0].GetProperty("threadId").GetString());
                Assert.Equal("run-1", events[^1].GetProperty("runId").GetString());
            }
        }
    }

    static async IAsyncEnumerable<ChatResponseUpdate> Failing()
    {
        yield return new(ChatRole.Assistant, "partial");
        await Task.CompletedTask;
        throw new InvalidOperationException("secret-provider-details");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stream_failures_send_an_error_without_reporting_success_or_exposing_exception_details(bool vercel)
    {
        var (context, body) = Context();
        using (body)
        {
            var result = vercel ? Failing().UsingVercelDataProtocol() : Failing().UsingAgentUserInteractionProtocol();
            await result.ExecuteAsync(context);
            var types = Events(body).Select(e => e.GetProperty("type").GetString()).ToArray();
            Assert.Equal(vercel ? "error" : "RUN_ERROR", types[^1]);
            Assert.DoesNotContain(vercel ? "finish" : "RUN_FINISHED", types);
            Assert.DoesNotContain("secret-provider-details", Encoding.UTF8.GetString(body.ToArray()));
        }
    }

    [Fact]
    public async Task Disconnect_cancels_enumeration_instead_of_being_converted_to_a_successful_stream()
    {
        var (context, body) = Context();
        using (body)
        {
            context.RequestAborted = new CancellationToken(canceled: true);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Failing().UsingVercelDataProtocol().ExecuteAsync(context));
        }
    }
}
