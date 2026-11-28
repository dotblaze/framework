using System.Text.Json;
using DotBlaze.ArtificialIntelligence;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

public partial class AiGatewayTest
{
    [Theory]
    [InlineData("claude-sonnet-4-5", ReasoningEffort.Low, 1024)]
    [InlineData("claude-opus-4-1", ReasoningEffort.Medium, 8192)]
    [InlineData("claude-haiku-4-5-20251001", ReasoningEffort.High, 16384)]
    [InlineData("claude-sonnet-4-20250514", ReasoningEffort.ExtraHigh, 32768)]
    public async Task Anthropic_legacy_reasoning_maps_budgets_without_mutating_options(string model, ReasoningEffort effort, int budget)
    {
        using var transport = new Transport(_ => Json(TextReply("anthropic", "ok")));
        using var client = Manager(transport).Chat(new("claude", model));
        var options = new ChatOptions { Reasoning = new() { Effort = effort, Output = ReasoningOutput.Summary } };
        await client.GetResponseAsync([new(ChatRole.User, "think")], options);
        var body = Assert.Single(transport.Requests).Body;
        Assert.Equal("enabled", body.GetProperty("thinking").GetProperty("type").GetString());
        Assert.Equal(budget, body.GetProperty("thinking").GetProperty("budget_tokens").GetInt32());
        Assert.Equal("summarized", body.GetProperty("thinking").GetProperty("display").GetString());
        Assert.Equal(budget + 4096, body.GetProperty("max_tokens").GetInt32());
        Assert.Null(options.MaxOutputTokens);
    }

    [Theory]
    [InlineData("claude-sonnet-4-6")]
    [InlineData("claude-opus-5-5")]
    public async Task Anthropic_adaptive_reasoning_preserves_schema_and_cache(string model)
    {
        using var transport = new Transport(_ => Json(TextReply("anthropic", "ok")));
        using var client = Manager(transport).Chat(new("claude", model));
        await client.GetResponseAsync([new(ChatRole.User, "think")], new()
        {
            Reasoning = new() { Effort = ReasoningEffort.Medium, Output = ReasoningOutput.None },
            ResponseFormat = ChatResponseFormat.ForJsonSchema(JsonSerializer.SerializeToElement(new { type = "object", properties = new { } })),
            AdditionalProperties = new() { [AiChatOptions.CachePrompt] = true, [AiChatOptions.CacheTtl] = "1h" },
        });
        var body = Assert.Single(transport.Requests).Body;
        Assert.Equal("adaptive", body.GetProperty("thinking").GetProperty("type").GetString());
        Assert.Equal("omitted", body.GetProperty("thinking").GetProperty("display").GetString());
        Assert.Equal("medium", body.GetProperty("output_config").GetProperty("effort").GetString());
        Assert.Equal("json_schema", body.GetProperty("output_config").GetProperty("format").GetProperty("type").GetString());
        Assert.Equal("1h", body.GetProperty("cache_control").GetProperty("ttl").GetString());
    }

    [Theory]
    [InlineData("gemini-2.5-flash", ReasoningEffort.None, "thinkingBudget", "0")]
    [InlineData("models/gemini-2.5-pro", ReasoningEffort.ExtraHigh, "thinkingBudget", "32768")]
    [InlineData("gemini-2.5-flash", ReasoningEffort.ExtraHigh, "thinkingBudget", "24576")]
    [InlineData("gemini-3-pro-preview", ReasoningEffort.Medium, "thinkingLevel", "HIGH")]
    [InlineData("gemini-3-flash-preview", ReasoningEffort.Medium, "thinkingLevel", "MEDIUM")]
    [InlineData("gemini-3-pro-preview", ReasoningEffort.Low, "thinkingLevel", "LOW")]
    public async Task Gemini_reasoning_maps_model_specific_controls(string model, ReasoningEffort effort, string key, string value)
    {
        using var transport = new Transport(_ => Json(TextReply("gemini", "ok")));
        using var client = Manager(transport).Chat(new("google", model));
        await client.GetResponseAsync([new(ChatRole.User, "think")], new() { Reasoning = new() { Effort = effort, Output = ReasoningOutput.Summary } });
        var config = Assert.Single(transport.Requests).Body.GetProperty("generationConfig").GetProperty("thinkingConfig");
        Assert.Equal(value, config.GetProperty(key).ToString());
        Assert.True(config.GetProperty("includeThoughts").GetBoolean());
    }

    [Fact]
    public async Task Unsupported_reasoning_fails_before_HTTP()
    {
        using var transport = new Transport(_ => throw new InvalidOperationException("HTTP must not run"));
        using var claude = Manager(transport).Chat(new("claude", "claude-sonnet-4-5"));
        await Assert.ThrowsAsync<ArgumentException>(() => claude.GetResponseAsync([new(ChatRole.User, "x")], new()
        { Reasoning = new() { Effort = ReasoningEffort.Low }, MaxOutputTokens = 1024 }));
        await Assert.ThrowsAsync<NotSupportedException>(() => claude.GetResponseAsync([new(ChatRole.User, "x")], new()
        { Reasoning = new() { Effort = ReasoningEffort.Low }, Temperature = .5f }));
        await Assert.ThrowsAsync<NotSupportedException>(() => claude.GetResponseAsync([new(ChatRole.User, "x")], new()
        { Reasoning = new() { Effort = ReasoningEffort.Low }, ToolMode = ChatToolMode.RequireAny }));
        using var gemini = Manager(transport).Chat(new("google", "gemini-2.5-pro"));
        await Assert.ThrowsAsync<NotSupportedException>(() => gemini.GetResponseAsync([new(ChatRole.User, "x")], new()
        { Reasoning = new() { Effort = ReasoningEffort.None } }));
        Assert.Empty(transport.Requests);
    }

    const string AnthropicFetch = """
        {"id":"fetch","model":"claude-test","stop_reason":"end_turn","content":[
          {"type":"redacted_thinking","data":"opaque"},
          {"type":"server_tool_use","id":"fetch_1","name":"web_fetch","input":{"url":"https://example.test/article"}},
          {"type":"web_fetch_tool_result","tool_use_id":"fetch_1","content":{"type":"web_fetch_result","url":"https://example.test/article","content":{"type":"document","source":{"type":"text","media_type":"text/plain","data":"Article"}}}},
          {"type":"text","text":"Summary","citations":[{"type":"char_location","document_index":0,"start_char_index":0,"end_char_index":7,"cited_text":"Article"}]}
        ]}
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Anthropic_web_fetch_and_redacted_thinking_survive_pause_streaming_and_replay(bool streaming)
    {
        var count = 0;
        using var transport = new Transport(sent =>
        {
            var reply = count++ == 0 ? AnthropicFetch.Replace("end_turn", "pause_turn") : AnthropicFetch;
            return sent.Body.GetProperty("stream").GetBoolean() ? Sse(HostedStream("anthropic", reply).Replace("\"stop_reason\":\"end_turn\"", count == 1 ? "\"stop_reason\":\"pause_turn\"" : "\"stop_reason\":\"end_turn\"")) : Json(reply);
        });
        using var client = Manager(transport).Chat(new("claude"));
        var options = new ChatOptions { Tools = [new HostedWebFetchTool(new Dictionary<string, object?>
        { ["allowed_domains"] = new[] { "example.test" }, ["max_uses"] = 2, ["citations"] = new { enabled = true } })] };
        var response = streaming
            ? await client.GetStreamingResponseAsync([new(ChatRole.User, "fetch")], options).ToChatResponseAsync()
            : await client.GetResponseAsync([new(ChatRole.User, "fetch")], options);
        Assert.Equal(2, transport.Requests.Count);
        var tool = transport.Requests[0].Body.GetProperty("tools")[0];
        Assert.Equal("web_fetch_20250910", tool.GetProperty("type").GetString());
        Assert.Equal("example.test", tool.GetProperty("allowed_domains")[0].GetString());
        Assert.Contains(response.Messages.SelectMany(m => m.Contents), c => c is ToolResultContent);
        Assert.Contains(response.Messages.SelectMany(m => m.Contents), c => c.AdditionalProperties?.ContainsKey("dotblaze.citations") == true);
        Assert.Contains("web_fetch_tool_result", transport.Requests[1].Body.GetRawText());
        Assert.Contains("redacted_thinking", transport.Requests[1].Body.GetRawText());
        var replay = JsonSerializer.Deserialize<List<ChatMessage>>(JsonSerializer.Serialize(response.Messages))!;
        await client.GetResponseAsync([new(ChatRole.User, "fetch"), .. replay], options);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Gemini_fetch_metadata_and_reasoning_signatures_survive_replay(bool streaming)
    {
        const string reply = """
            {"responseId":"r","candidates":[{"finishReason":"STOP","content":{"role":"model","parts":[
              {"text":"summary","thought":true,"thoughtSignature":"opaque"},{"text":"answer"}]},
              "urlContextMetadata":{"urlMetadata":[{"retrievedUrl":"https://example.test","urlRetrievalStatus":"URL_RETRIEVAL_STATUS_SUCCESS"}]}}]}
            """;
        using var transport = new Transport(sent => sent.Uri.AbsolutePath.EndsWith(":streamGenerateContent") ? Sse(Event(JsonSerializer.Deserialize<JsonElement>(reply))) : Json(reply));
        using var client = Manager(transport).Chat(new("google", "gemini-2.5-flash"));
        var options = new ChatOptions { Tools = [new HostedWebFetchTool()], Reasoning = new() { Effort = ReasoningEffort.Low, Output = ReasoningOutput.Summary } };
        var response = streaming ? await client.GetStreamingResponseAsync([new(ChatRole.User, "read")], options).ToChatResponseAsync()
            : await client.GetResponseAsync([new(ChatRole.User, "read")], options);
        Assert.Contains(response.Messages.SelectMany(m => m.Contents), c => c.AdditionalProperties?.ContainsKey("dotblaze.citations") == true);
        var history = JsonSerializer.Deserialize<List<ChatMessage>>(JsonSerializer.Serialize(response.Messages))!;
        await client.GetResponseAsync([new(ChatRole.User, "read"), .. history], options);
        Assert.Contains("opaque", transport.Requests[1].Body.GetRawText());
        Assert.DoesNotContain("urlMetadata", transport.Requests[1].Body.GetRawText());
    }

    [Theory]
    [InlineData("claude-opus-5-5", "xhigh")]
    [InlineData("claude-opus-4-6", "max")]
    [InlineData("claude-sonnet-4-6", "max")]
    public async Task Anthropic_extra_high_maps_to_supported_effort(string model, string expected)
    {
        using var transport = new Transport(_ => Json(TextReply("anthropic", "ok")));
        using var client = Manager(transport).Chat(new("claude", model));
        await client.GetResponseAsync([new(ChatRole.User, "think")], new() { Reasoning = new() { Effort = ReasoningEffort.ExtraHigh } });
        Assert.Equal(expected, Assert.Single(transport.Requests).Body.GetProperty("output_config").GetProperty("effort").GetString());
    }

    [Theory]
    [InlineData("max_uses", 0)]
    [InlineData("max_content_tokens", -1)]
    public async Task Anthropic_fetch_rejects_invalid_limits(string key, int value)
    {
        using var transport = new Transport(_ => throw new InvalidOperationException("HTTP must not run"));
        using var client = Manager(transport).Chat(new("claude"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetResponseAsync([new(ChatRole.User, "x")], new()
        { Tools = [new HostedWebFetchTool(new Dictionary<string, object?> { [key] = value })] }));
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task Hosted_fetch_rejects_unsupported_providers_and_Gemini_filter_options()
    {
        using var transport = new Transport(_ => Json(TextReply("gemini", "ok")));
        var manager = Manager(transport);
        foreach (var provider in new[] { "gpt", "compatible" })
        {
            using var client = manager.Chat(new(provider));
            await Assert.ThrowsAsync<NotSupportedException>(() => client.GetResponseAsync([new(ChatRole.User, "x")], new() { Tools = [new HostedWebFetchTool()] }));
        }
        using var gemini = manager.Chat(new("google"));
        await Assert.ThrowsAsync<NotSupportedException>(() => gemini.GetResponseAsync([new(ChatRole.User, "x")], new()
        { Tools = [new HostedWebFetchTool(new Dictionary<string, object?> { ["allowed_domains"] = new[] { "example.test" } })] }));
        await gemini.GetResponseAsync([new(ChatRole.User, "x")], new() { Tools = [new HostedWebFetchTool()] });
        Assert.True(Assert.Single(transport.Requests).Body.GetProperty("tools")[0].TryGetProperty("urlContext", out _));
    }
}

public partial class AiProviderTest
{
    static AiManager MistralManager(HttpStub http) => new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    { ["ai:default"] = "voice", ["ai:providers:voice:driver"] = "mistral", ["ai:providers:voice:key"] = "test-key" }).Build(),
        http, new ServiceCollection().BuildServiceProvider());

    [Fact]
    public async Task Mistral_transcription_and_diarization_use_native_fields_and_preserve_timestamps()
    {
        using var http = new HttpStub(_ => Json("""{"model":"voxtral-mini-latest","text":"Hello world","segments":[{"speaker_id":"speaker_1","text":"Hello","start":0.2,"end":1.1},{"speaker_id":"speaker_2","text":"world","start":1.2,"end":2.4}]}"""));
        var ai = MistralManager(http);
        Assert.Equal("Hello world", (await ai.Generate(new TranscribeAudio([1, 2], "voice.wav", "en"))).Value);
        var transcript = (await ai.Generate(new TranscribeSpeakers([1, 2], "voice.wav", "en"))).Value;
        Assert.Equal("speaker_2", transcript.Segments[1].Speaker);
        Assert.Equal(1.2, transcript.Segments[1].Start);
        Assert.Equal(2.4, transcript.Segments[1].End);
        foreach (var request in http.Requests)
        {
            Assert.Equal("https://api.mistral.ai/v1/audio/transcriptions", request.Uri.AbsoluteUri);
            Assert.Equal("Bearer test-key", request.Authorization);
            Assert.Contains("voxtral-mini-latest", request.Body);
            Assert.Contains("name=language", request.Body);
            Assert.DoesNotContain("response_format", request.Body);
        }
        Assert.DoesNotContain("diarize", http.Requests[0].Body);
        Assert.Contains("name=diarize", http.Requests[1].Body);
        Assert.Contains("name=timestamp_granularities", http.Requests[1].Body);
        Assert.Contains("segment", http.Requests[1].Body);
    }

    [Theory]
    [InlineData("null", "0", "1")]
    [InlineData("\"speaker_1\"", "null", "1")]
    [InlineData("\"speaker_1\"", "2", "1")]
    public async Task Mistral_rejects_invalid_diarized_segments(string speaker, string start, string end)
    {
        using var http = new HttpStub(_ => Json($$"""{"text":"Hello","segments":[{"speaker_id":{{speaker}},"text":"Hello","start":{{start}},"end":{{end}}}]}"""));
        await Assert.ThrowsAsync<JsonException>(() => MistralManager(http).Generate(new TranscribeSpeakers([1], "voice.wav")));
    }
}
