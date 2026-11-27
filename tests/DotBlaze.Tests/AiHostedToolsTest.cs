using System.Text.Json;
using DotBlaze.ArtificialIntelligence;
using Microsoft.Extensions.AI;

namespace DotBlaze.Tests;

public partial class AiGatewayTest
{
    const string OpenAiHosted = """
        {"id":"resp_hosted","status":"completed","model":"gpt-test","output":[
          {"type":"web_search_call","id":"ws_1","status":"completed","action":{"type":"search","query":"weather"}},
          {"type":"file_search_call","id":"fs_1","status":"completed","queries":["policy"],"results":[]},
          {"type":"code_interpreter_call","id":"ci_1","status":"completed","container_id":"container_1","code":"print(42)","outputs":[{"type":"logs","logs":"42"}]},
          {"type":"message","id":"msg_hosted","role":"assistant","content":[{"type":"output_text","text":"42","annotations":[{"type":"url_citation","url":"https://example.test","title":"Source","start_index":0,"end_index":2}]}]}
        ]}
        """;
    const string AnthropicHosted = """
        {"id":"msg_hosted","model":"claude-test","stop_reason":"end_turn","container":{"id":"container_1"},"content":[
          {"type":"server_tool_use","id":"search_1","name":"web_search","input":{"query":"weather"}},
          {"type":"web_search_tool_result","tool_use_id":"search_1","content":[{"type":"web_search_result","url":"https://example.test","title":"Source","encrypted_content":"opaque"}]},
          {"type":"text","text":"42","citations":[{"type":"web_search_result_location","url":"https://example.test","title":"Source","encrypted_index":"opaque"}]}
        ]}
        """;
    const string GeminiHosted = """
        {"responseId":"hosted","modelVersion":"gemini-test","candidates":[{"finishReason":"STOP","content":{"role":"model","parts":[
          {"executableCode":{"language":"PYTHON","code":"print(42)"}},
          {"codeExecutionResult":{"outcome":"OUTCOME_OK","output":"42"}},
          {"text":"42"}
        ]},"groundingMetadata":{"groundingChunks":[{"web":{"uri":"https://example.test","title":"Source"}}]}}]}
        """;

    static string HostedStream(string driver, string reply)
    {
        using var json = JsonDocument.Parse(reply);
        var root = json.RootElement;
        if (driver == "openai") return Event(new { type = "response.web_search_call.in_progress" }) + Event(new { type = "response.completed", response = root });
        if (driver == "gemini") return Event(root);
        var result = Event(new { type = "message_start", message = new { id = "msg_hosted", model = "claude-test", container = new { id = "container_1" } } });
        var index = 0;
        foreach (var block in root.GetProperty("content").EnumerateArray())
        {
            result += Event(new { type = "content_block_start", index, content_block = block });
            result += Event(new { type = "content_block_stop", index = index++ });
        }
        return result + Event(new { type = "message_delta", delta = new { stop_reason = "end_turn" } }) + Event(new { type = "message_stop" });
    }

    [Theory]
    [InlineData("openai", false)]
    [InlineData("openai", true)]
    [InlineData("anthropic", false)]
    [InlineData("anthropic", true)]
    [InlineData("gemini", false)]
    [InlineData("gemini", true)]
    public async Task Hosted_tools_are_mapped_streamed_and_replayed_without_local_execution(string driver, bool streaming)
    {
        var reply = driver switch { "openai" => OpenAiHosted, "anthropic" => AnthropicHosted, _ => GeminiHosted };
        using var transport = new Transport(sent => (sent.Body.TryGetProperty("stream", out var stream) && stream.GetBoolean()) || sent.Uri.AbsolutePath.EndsWith(":streamGenerateContent")
            ? Sse(HostedStream(driver, reply)) : Json(reply));
        var manager = Manager(transport);
        using var client = manager.Chat(new(Provider(driver)));
        var options = new ChatOptions { Tools = [new HostedWebSearchTool(), new HostedCodeInterpreterTool()] };
        if (driver != "anthropic") options.Tools.Add(new HostedFileSearchTool { Inputs = [new HostedVectorStoreContent(driver == "gemini" ? "fileSearchStores/s" : "vs_1")] });
        var agent = new Agent(manager).WithTools(options.Tools);
        var response = streaming
            ? await agent.Stream("find it", new(Provider(driver))).ToChatResponseAsync()
            : (await agent.Prompt("find it", new(Provider(driver)))).Response;
        Assert.Equal("42", response.Text);
        Assert.Contains(response.Messages.SelectMany(m => m.Contents), c => c.AdditionalProperties?.ContainsKey("dotblaze.citations") == true);
        Assert.Contains(response.Messages.SelectMany(m => m.Contents), c => c is ToolCallContent and not FunctionCallContent);
        var history = JsonSerializer.Deserialize<List<ChatMessage>>(JsonSerializer.Serialize(response.Messages))!;
        if (driver == "gemini")
        {
            var contents = history.SelectMany(m => m.Contents).ToList();
            Assert.Equal(Assert.Single(contents.OfType<ToolCallContent>()).CallId, Assert.Single(contents.OfType<ToolResultContent>()).CallId);
        }
        await client.GetResponseAsync([new(ChatRole.User, "find it"), .. history, new(ChatRole.User, "again")], options);
        Assert.Equal(2, transport.Requests.Count);
        if (driver == "anthropic") Assert.Equal("container_1", transport.Requests[1].Body.GetProperty("container").GetString());
        Assert.Contains(driver == "openai" ? "web_search_call" : driver == "anthropic" ? "server_tool_use" : "executableCode",
            transport.Requests[1].Body.GetRawText());
    }

    [Fact]
    public async Task OpenAI_hosted_tool_settings_are_sent_and_unsupported_compatible_tools_fail_before_HTTP()
    {
        using var transport = new Transport(_ => Json(OpenAiHosted));
        using var client = Manager(transport).Chat(new("gpt"));
        await client.GetResponseAsync([new(ChatRole.User, "search")], new()
        {
            Tools = [
                new HostedFileSearchTool(new Dictionary<string, object?> { ["filters"] = new VectorSearchFilter("tenant", "a").ToProviderFilter() })
                    { Inputs = [new HostedVectorStoreContent("vs_1")], MaximumResultCount = 3 },
                new HostedCodeInterpreterTool { Inputs = [new HostedFileContent("file_1")] },
            ],
        });
        var tools = transport.Requests[0].Body.GetProperty("tools");
        Assert.Equal("vs_1", tools[0].GetProperty("vector_store_ids")[0].GetString());
        Assert.Equal("a", tools[0].GetProperty("filters").GetProperty("value").GetString());
        Assert.Equal("file_1", tools[1].GetProperty("container").GetProperty("file_ids")[0].GetString());
        using var compatible = Manager(transport).Chat(new("compatible"));
        await Assert.ThrowsAsync<NotSupportedException>(() => compatible.GetResponseAsync([new(ChatRole.User, "unsupported")], new() { Tools = [new HostedWebSearchTool()] }));
        Assert.Single(transport.Requests);
    }
}
