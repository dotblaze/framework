using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace DotBlaze.Tests;

public partial class AiContinuationTest
{
    static string StreamEvent(string type, int sequence, object? response = null, string? itemId = null, string? delta = null, object? item = null) =>
        "data: " + JsonSerializer.Serialize(new { type, sequence_number = sequence, response, item_id = itemId, delta, item, content_index = 0 }) + "\n\n";
    static HttpResponseMessage StreamReply(string events) => new(HttpStatusCode.OK)
    { Content = new StringContent(events, Encoding.UTF8, "text/event-stream") };
    static object Message(string id, string text) => new { id, type = "message", role = "assistant", content = new[] { new { type = "output_text", text } } };
    static object Terminal(params object[] output) => new { id = "resp_test", model = "gpt-test", status = "completed", output };
    static string Start => StreamEvent("response.created", 0, new { id = "resp_test", model = "gpt-test" });

    [Fact]
    public async Task Interrupted_background_stream_resumes_without_repeating_text()
    {
        var first = Start + StreamEvent("response.output_text.delta", 1, itemId: "msg_1", delta: "Hello ");
        var second = StreamEvent("response.output_text.delta", 1, itemId: "msg_1", delta: "Hello ")
            + StreamEvent("response.output_text.delta", 2, itemId: "msg_1", delta: "world")
            + StreamEvent("response.output_item.done", 3, item: Message("msg_1", "Hello world"))
            + StreamEvent("response.completed", 4, Terminal(Message("msg_1", "Hello world")));
        using var http = new Transport(r => StreamReply(r.Method == "POST" ? first : second));
        ResponseContinuationToken? checkpoint = null;
        var text = new StringBuilder();
        using (var client = Client(http))
            await Assert.ThrowsAsync<InvalidDataException>(async () =>
            {
                await foreach (var update in client.GetStreamingResponseAsync([new(ChatRole.User, "hi")], new() { AllowBackgroundResponses = true }))
                { text.Append(update.Text); checkpoint = update.ContinuationToken ?? checkpoint; }
            });
        Assert.NotNull(checkpoint);
        using var resumed = Client(http);
        ChatResponseUpdate? last = null;
        await foreach (var update in resumed.GetStreamingResponseAsync([], new() { ContinuationToken = ResponseContinuationToken.FromBytes(checkpoint!.ToBytes()) }))
        { text.Append(update.Text); last = update; }
        Assert.Equal("Hello world", text.ToString());
        Assert.Equal(ChatFinishReason.Stop, last!.FinishReason);
        Assert.Null(last.ContinuationToken);
        Assert.Equal("resp_test", last.ConversationId);
        Assert.Equal("?stream=true&starting_after=1", http.Requests[1].Uri.Query);
        Assert.Equal("GET", http.Requests[1].Method);
        Assert.Empty(http.Requests[1].Body);
    }

    [Fact]
    public async Task Terminal_checkpoint_replays_only_undelivered_tool_calls()
    {
        object Call(string id) => new { type = "function_call", id, call_id = "call_" + id, name = "work", status = "completed", arguments = "{}" };
        var terminal = StreamEvent("response.completed", 2, Terminal(Call("fc_1"), Call("fc_2")));
        using var http = new Transport(r => StreamReply(r.Method == "POST" ? Start + StreamEvent("response.output_item.added", 1, item: Call("fc_1")) + terminal : terminal));
        using var client = Client(http);
        ResponseContinuationToken? checkpoint = null;
        var calls = new List<string>();
        await foreach (var update in client.GetStreamingResponseAsync([new(ChatRole.User, "work")], new() { AllowBackgroundResponses = true }))
        {
            calls.AddRange(update.Contents.OfType<FunctionCallContent>().Select(c => c.CallId));
            checkpoint = update.ContinuationToken;
            if (calls.Count == 1) break;
        }
        Assert.NotNull(checkpoint);
        await foreach (var update in client.GetStreamingResponseAsync([], new() { ContinuationToken = checkpoint }))
            calls.AddRange(update.Contents.OfType<FunctionCallContent>().Select(c => c.CallId));
        Assert.Equal(new[] { "call_fc_1", "call_fc_2" }, calls);
        Assert.Equal("?stream=true&starting_after=1", http.Requests[1].Uri.Query);
    }

    [Theory]
    [InlineData("tamper")]
    [InlineData("account")]
    [InlineData("new-input")]
    [InlineData("poll")]
    public async Task Stream_tokens_reject_invalid_scope_and_wrong_use(string kind)
    {
        using var http = new Transport(_ => StreamReply(Start));
        using var client = Client(http);
        ResponseContinuationToken? checkpoint = null;
        await foreach (var update in client.GetStreamingResponseAsync([], new() { AllowBackgroundResponses = true }))
        { checkpoint = update.ContinuationToken; break; }
        if (kind == "tamper")
        { var bytes = checkpoint!.ToBytes().ToArray(); bytes[10] ^= 1; checkpoint = ResponseContinuationToken.FromBytes(bytes); }
        using var target = Client(http, kind == "account" ? Config(key: "another") : null);
        var options = new ChatOptions { ContinuationToken = checkpoint };
        if (kind == "poll") await Assert.ThrowsAsync<ArgumentException>(() => target.GetResponseAsync([], options));
        else await Assert.ThrowsAsync<ArgumentException>(async () =>
        { await foreach (var _ in target.GetStreamingResponseAsync(kind == "new-input" ? [new(ChatRole.User, "new")] : [], options)) { } });
        Assert.Single(http.Requests);
    }

    [Fact]
    public async Task Resume_retains_reasoning_state_and_skips_keepalive_checkpoints()
    {
        var reasoning = new { id = "rs_1", type = "reasoning", summary = new[] { new { text = "first second" } }, encrypted_content = "opaque" };
        var first = Start + StreamEvent("response.reasoning_summary_text.delta", 1, itemId: "rs_1", delta: "first ")
            + StreamEvent("response.keepalive", 999);
        var second = StreamEvent("response.reasoning_summary_text.delta", 2, itemId: "rs_1", delta: "second")
            + StreamEvent("response.completed", 3, Terminal(reasoning));
        using var http = new Transport(r => StreamReply(r.Method == "POST" ? first : second));
        using var client = Client(http);
        ResponseContinuationToken? checkpoint = null;
        var thoughts = new List<TextReasoningContent>();
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            await foreach (var update in client.GetStreamingResponseAsync([], new() { AllowBackgroundResponses = true }))
            { thoughts.AddRange(update.Contents.OfType<TextReasoningContent>()); checkpoint = update.ContinuationToken ?? checkpoint; }
        });
        await foreach (var update in client.GetStreamingResponseAsync([], new() { ContinuationToken = checkpoint }))
            thoughts.AddRange(update.Contents.OfType<TextReasoningContent>());
        Assert.Equal("first second", string.Concat(thoughts.Select(t => t.Text)));
        Assert.Equal("opaque", thoughts.Last().ProtectedData);
        Assert.Equal("?stream=true&starting_after=1", http.Requests[1].Uri.Query);
    }

    [Fact]
    public async Task Resume_checks_response_identity_and_cancellation()
    {
        using var http = new Transport(r => StreamReply(r.Method == "POST" ? Start
            : StreamEvent("response.in_progress", 1, new { id = "resp_wrong" })));
        using var client = Client(http);
        ResponseContinuationToken? checkpoint = null;
        await foreach (var update in client.GetStreamingResponseAsync([], new() { AllowBackgroundResponses = true }))
        { checkpoint = update.ContinuationToken; break; }
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        { await foreach (var _ in client.GetStreamingResponseAsync([], new() { ContinuationToken = checkpoint }, cancel.Token)) { } });
        Assert.Single(http.Requests);
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
        { await foreach (var _ in client.GetStreamingResponseAsync([], new() { ContinuationToken = checkpoint })) { } });
    }

    [Theory]
    [InlineData("failed")]
    [InlineData("cancelled")]
    [InlineData("incomplete")]
    public async Task Invalid_terminal_never_releases_deferred_calls(string status)
    {
        var call = new { type = "function_call", id = "fc_1", call_id = "call_1", name = "work", status = "completed", arguments = "{}" };
        using var http = new Transport(_ => StreamReply(Start + StreamEvent("response.output_item.added", 1, item: call)
            + StreamEvent("response." + status, 2, new { id = "resp_test", status, output = new[] { call } })));
        using var client = Client(http);
        var calls = new List<FunctionCallContent>();
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
        { await foreach (var update in client.GetStreamingResponseAsync([], new() { AllowBackgroundResponses = true })) calls.AddRange(update.Contents.OfType<FunctionCallContent>()); });
        Assert.Empty(calls);
    }
}
