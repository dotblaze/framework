using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text;
using System.Text.Json;
using DotBlaze.ArtificialIntelligence;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

[Collection("database")]
public class AiGatewayTest
{
    sealed record Sent(Uri Uri, JsonElement Body, Dictionary<string, string> Headers);

    sealed class Transport(Func<Sent, HttpResponseMessage> respond) : HttpMessageHandler, IHttpClientFactory
    {
        public List<Sent> Requests { get; } = [];
        public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(100);
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { Timeout = Timeout };
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var sent = new Sent(request.RequestUri!, body.RootElement.Clone(),
                request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase));
            Requests.Add(sent);
            return respond(sent);
        }
    }

    static IConfiguration Configuration() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ai:providers:claude:driver"] = "anthropic",
        ["ai:providers:claude:key"] = "anthropic-secret",
        ["ai:providers:claude:models:text"] = "claude-test",
        ["ai:providers:claude:headers:X-Tenant"] = "tenant-1",
        ["ai:providers:google:driver"] = "gemini",
        ["ai:providers:google:key"] = "gemini-secret",
        ["ai:providers:google:models:text"] = "gemini-test",
        ["ai:providers:google:headers:X-Tenant"] = "tenant-2",
        ["ai:providers:gpt:driver"] = "openai",
        ["ai:providers:gpt:key"] = "openai-secret",
        ["ai:providers:gpt:models:text"] = "gpt-test",
        ["ai:providers:compatible:driver"] = "openai-compatible",
        ["ai:providers:compatible:url"] = "https://local.test/v1/",
        ["ai:providers:compatible:models:text"] = "local-model",
    }).Build();

    static AiManager Manager(Transport transport, IServiceProvider? services = null) =>
        new(Configuration(), transport, services ?? new ServiceCollection().BuildServiceProvider());
    static string Provider(string driver) => driver switch { "anthropic" => "claude", "gemini" => "google", _ => "gpt" };
    static HttpResponseMessage Json(string value) => new(HttpStatusCode.OK) { Content = new StringContent(value, Encoding.UTF8, "application/json") };
    static HttpResponseMessage Sse(string value) => new(HttpStatusCode.OK) { Content = new StringContent(value, Encoding.UTF8, "text/event-stream") };
    static string Event(object value) => "data: " + JsonSerializer.Serialize(value) + "\n\n";

    static string TextReply(string driver, string text) => driver == "anthropic"
        ? JsonSerializer.Serialize(new
        {
            id = "msg_text", model = "claude-test", role = "assistant", stop_reason = "end_turn",
            content = new[] { new { type = "text", text } },
            usage = new { input_tokens = 5, output_tokens = 2, cache_read_input_tokens = 3, cache_creation_input_tokens = 1 },
        })
        : driver == "gemini" ? JsonSerializer.Serialize(new
        {
            responseId = "gemini_text", modelVersion = "gemini-test",
            candidates = new[] { new { content = new { role = "model", parts = new[] { new { text } } }, finishReason = "STOP" } },
            usageMetadata = new { promptTokenCount = 5, candidatesTokenCount = 2, thoughtsTokenCount = 1, totalTokenCount = 8, cachedContentTokenCount = 3 },
        }) : JsonSerializer.Serialize(new
        {
            id = "chat_text", model = "gpt-test",
            choices = new[] { new { index = 0, message = new { role = "assistant", content = text }, finish_reason = "stop" } },
            usage = new { prompt_tokens = 5, completion_tokens = 3, total_tokens = 8,
                prompt_tokens_details = new { cached_tokens = 3 }, completion_tokens_details = new { reasoning_tokens = 1 } },
        });

    const string AnthropicTool = """{"id":"msg_tool","model":"claude-test","role":"assistant","content":[{"type":"tool_use","id":"call-1","name":"sum","input":{"a":1,"b":2}}],"stop_reason":"tool_use","usage":{"input_tokens":4,"output_tokens":1}}""";
    const string GeminiTool = """{"responseId":"gemini_tool","modelVersion":"gemini-test","candidates":[{"content":{"role":"model","parts":[{"functionCall":{"name":"sum","args":{"a":1,"b":2},"id":"call-1"},"thoughtSignature":"opaque-signature"}]},"finishReason":"STOP"}],"usageMetadata":{"promptTokenCount":4,"candidatesTokenCount":1,"totalTokenCount":5}}""";
    const string OpenAiTool = """{"id":"chat_tool","model":"gpt-test","choices":[{"index":0,"message":{"role":"assistant","content":null,"tool_calls":[{"id":"call-1","type":"function","function":{"name":"sum","arguments":"{\"a\":1,\"b\":2}"}}]},"finish_reason":"tool_calls"}],"usage":{"prompt_tokens":4,"completion_tokens":1,"total_tokens":5}}""";
    static string ToolReply(string driver) => driver switch { "anthropic" => AnthropicTool, "gemini" => GeminiTool, _ => OpenAiTool };

    static string StreamReply(string driver, string reply)
    {
        if (driver == "gemini") return "data: " + reply + "\n\n";
        using var document = JsonDocument.Parse(reply);
        var root = document.RootElement;
        if (driver == "openai")
        {
            var choice = root.GetProperty("choices")[0];
            var message = choice.GetProperty("message");
            string chunks;
            if (message.TryGetProperty("tool_calls", out var calls))
            {
                var call = calls[0];
                var function = call.GetProperty("function");
                var arguments = function.GetProperty("arguments").GetString()!;
                var middle = arguments.Length / 2;
                chunks = Event(new
                {
                    id = "chat_tool", choices = new[] { new { index = 0, delta = new
                    {
                        role = "assistant", tool_calls = new[] { new { index = 0, id = call.GetProperty("id"), type = "function",
                            function = new { name = function.GetProperty("name"), arguments = arguments[..middle] } } },
                    } } },
                });
                chunks += Event(new
                {
                    id = "chat_tool", choices = new[] { new { index = 0, delta = new
                    {
                        tool_calls = new[] { new { index = 0, function = new { arguments = arguments[middle..] } } },
                    } } },
                });
            }
            else chunks = Event(new { id = "chat_text", choices = new[] { new { index = 0, delta = new { content = message.GetProperty("content") } } } });
            chunks += Event(new { choices = new[] { new { index = 0, delta = new { }, finish_reason = choice.GetProperty("finish_reason") } } });
            return chunks + Event(new { choices = Array.Empty<object>(), usage = root.GetProperty("usage") }) + "data: [DONE]\n\n";
        }
        var result = Event(new { type = "message_start", message = new { id = root.GetProperty("id"), model = "claude-test", usage = new { input_tokens = 4, output_tokens = 0 } } });
        var block = root.GetProperty("content")[0];
        if (block.GetProperty("type").GetString() == "tool_use")
        {
            var arguments = block.GetProperty("input").GetRawText();
            var middle = arguments.Length / 2;
            result += Event(new { type = "content_block_start", index = 0, content_block = new { type = "tool_use", id = block.GetProperty("id"), name = block.GetProperty("name"), input = new { } } });
            result += Event(new { type = "content_block_delta", index = 0, delta = new { type = "input_json_delta", partial_json = arguments[..middle] } });
            result += Event(new { type = "content_block_delta", index = 0, delta = new { type = "input_json_delta", partial_json = arguments[middle..] } });
        }
        else
        {
            result += Event(new { type = "content_block_start", index = 0, content_block = new { type = "text", text = "" } });
            result += Event(new { type = "content_block_delta", index = 0, delta = new { type = "text_delta", text = block.GetProperty("text").GetString() } });
        }
        result += Event(new { type = "content_block_stop", index = 0 });
        result += Event(new { type = "message_delta", delta = new { stop_reason = root.GetProperty("stop_reason") }, usage = new { output_tokens = 2 } });
        return result + Event(new { type = "message_stop" });
    }

    public sealed record Review([property: Range(1, 10)] int Score, string? Comment);

    [Theory]
    [InlineData("anthropic")]
    [InlineData("gemini")]
    public async Task Native_gateways_map_auth_system_messages_tools_and_structured_output(string driver)
    {
        using var transport = new Transport(_ => Json(TextReply(driver, """{"score":8,"comment":null}""")));
        using var services = new ServiceCollection().AddSingleton<InstrumentationHub>().BuildServiceProvider();
        var usage = new List<AiUsageRecorded>();
        using var subscription = services.GetRequiredService<InstrumentationHub>().Listen<AiUsageRecorded>(usage.Add);
        var options = new ChatOptions { MaxOutputTokens = 200, Temperature = .3f, TopP = .9f, TopK = 4, ToolMode = ChatToolMode.RequireSpecific("sum") };
        var agent = new Agent(Manager(transport, services)) { Instructions = "Be accurate." };
        agent.WithMessages([new(new ChatRole("developer"), "Return a score.")]);
        agent.WithTools([AIFunctionFactory.Create((int a, int b) => a + b, "sum")]);
        var result = await agent.Structured<Review>("Review this", new(Provider(driver)), options);
        Assert.Equal(8, result.Value.Score);
        Assert.Null(result.Value.Comment);
        Assert.Null(options.ResponseFormat);
        var sent = Assert.Single(transport.Requests);
        Assert.DoesNotContain("secret", sent.Uri.ToString());
        Assert.Equal(driver == "anthropic" ? "anthropic-secret" : "gemini-secret", sent.Headers[driver == "anthropic" ? "x-api-key" : "x-goog-api-key"]);
        Assert.Equal(driver == "anthropic" ? "tenant-1" : "tenant-2", sent.Headers["X-Tenant"]);
        if (driver == "anthropic")
        {
            Assert.Equal("https://api.anthropic.com/v1/messages", sent.Uri.ToString());
            Assert.Equal("2023-06-01", sent.Headers["anthropic-version"]);
            Assert.Equal("Be accurate.\nReturn a score.", sent.Body.GetProperty("system").GetString());
            Assert.Equal(200, sent.Body.GetProperty("max_tokens").GetInt32());
            Assert.Equal("sum", sent.Body.GetProperty("tool_choice").GetProperty("name").GetString());
            var schema = sent.Body.GetProperty("output_config").GetProperty("format").GetProperty("schema");
            Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
            Assert.True(schema.GetProperty("properties").GetProperty("comment").TryGetProperty("anyOf", out _));
            Assert.Equal("sum", sent.Body.GetProperty("tools")[0].GetProperty("name").GetString());
            Assert.Equal(11, result.Response.Usage!.TotalTokenCount);
            Assert.Equal(9, result.Response.Usage.InputTokenCount);
        }
        else
        {
            Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/gemini-test:generateContent", sent.Uri.ToString());
            Assert.Equal(2, sent.Body.GetProperty("systemInstruction").GetProperty("parts").GetArrayLength());
            Assert.Equal("Be accurate.", sent.Body.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString());
            Assert.Equal("application/json", sent.Body.GetProperty("generationConfig").GetProperty("responseMimeType").GetString());
            Assert.True(sent.Body.GetProperty("generationConfig").TryGetProperty("responseJsonSchema", out _));
            Assert.Equal("sum", sent.Body.GetProperty("toolConfig").GetProperty("functionCallingConfig").GetProperty("allowedFunctionNames")[0].GetString());
            Assert.Equal("sum", sent.Body.GetProperty("tools")[0].GetProperty("functionDeclarations")[0].GetProperty("name").GetString());
            Assert.Equal(8, result.Response.Usage!.TotalTokenCount);
            Assert.Equal(3, result.Response.Usage.OutputTokenCount);
        }
        Assert.Equal(3, result.Response.Usage.CachedInputTokenCount);
        Assert.Equal(Provider(driver), Assert.Single(usage).Provider);
    }

    [Theory]
    [InlineData("anthropic", false)]
    [InlineData("anthropic", true)]
    [InlineData("gemini", false)]
    [InlineData("gemini", true)]
    [InlineData("openai", false)]
    [InlineData("openai", true)]
    public async Task Native_tool_loops_execute_multiple_steps_and_replay_tool_results(string driver, bool streaming)
    {
        var requests = 0;
        using var transport = new Transport(_ =>
        {
            var tool = ToolReply(driver);
            var reply = ++requests switch
            {
                1 => tool,
                2 => tool.Replace("call-1", "call-2").Replace("\"a\":1", "\"a\":3").Replace("\"b\":2", "\"b\":4")
                    .Replace("\\\"a\\\":1", "\\\"a\\\":3").Replace("\\\"b\\\":2", "\\\"b\\\":4"),
                _ => TextReply(driver, "7"),
            };
            return streaming ? Sse(StreamReply(driver, reply)) : Json(reply);
        });
        var results = new List<int>();
        var agent = new Agent(Manager(transport)).WithTools([AIFunctionFactory.Create((int a, int b) => { results.Add(a + b); return a + b; }, "sum")]);
        if (streaming)
        {
            var response = await agent.Stream("Add twice", new(Provider(driver))).ToChatResponseAsync();
            Assert.Equal("7", response.Text);
        }
        else Assert.Equal("7", (await agent.Prompt("Add twice", new(Provider(driver)))).Text);
        Assert.Equal([3, 7], results);
        Assert.Equal(3, requests);
        var second = transport.Requests[1].Body;
        if (driver == "anthropic")
        {
            var result = second.GetProperty("messages").EnumerateArray().SelectMany(m => m.GetProperty("content").EnumerateArray())
                .Single(p => p.GetProperty("type").GetString() == "tool_result");
            Assert.Equal("call-1", result.GetProperty("tool_use_id").GetString());
            Assert.Equal("3", result.GetProperty("content").GetString());
        }
        else if (driver == "gemini")
        {
            var parts = second.GetProperty("contents").EnumerateArray().SelectMany(m => m.GetProperty("parts").EnumerateArray()).ToList();
            Assert.Equal("opaque-signature", parts.Single(p => p.TryGetProperty("functionCall", out _)).GetProperty("thoughtSignature").GetString());
            var result = parts.Single(p => p.TryGetProperty("functionResponse", out _)).GetProperty("functionResponse");
            Assert.Equal("call-1", result.GetProperty("id").GetString());
            Assert.Equal("sum", result.GetProperty("name").GetString());
            Assert.Equal(3, result.GetProperty("response").GetProperty("result").GetInt32());
        }
        else
        {
            var result = second.GetProperty("messages").EnumerateArray().Single(m => m.GetProperty("role").GetString() == "tool");
            Assert.Equal("call-1", result.GetProperty("tool_call_id").GetString());
            Assert.Equal("3", result.GetProperty("content").GetString());
        }
    }

    [Theory]
    [InlineData("anthropic")]
    [InlineData("gemini")]
    [InlineData("openai")]
    public async Task Stored_conversation_continuation_preserves_native_tool_metadata(string driver)
    {
        var requests = 0;
        using var transport = new Transport(_ => Json(++requests == 1 ? ToolReply(driver) : TextReply(driver, "3")));
        var app = await TestApp.Create(configure: services => new AiServiceProvider().Register(services, Configuration()));
        await app.Run(async () =>
        {
            var store = Facade.Resolve<IConversationStore>();
            var first = await new Agent(Manager(transport), store).ForUser("user:1")
                .WithTools([AIFunctionFactory.Create((int a, int b) => a + b, "sum")]).Prompt("sum", new(Provider(driver)));
            await new Agent(Manager(transport), store).Continue(first.ConversationId!, "user:1").Prompt("again", new(Provider(driver)));
            Assert.Equal(3, requests);
            var history = transport.Requests[2].Body.GetRawText();
            Assert.Contains(driver switch
            {
                "anthropic" => "\"tool_use_id\":\"call-1\"",
                "gemini" => "\"thoughtSignature\":\"opaque-signature\"",
                _ => "\"tool_call_id\":\"call-1\"",
            }, history);
            Assert.Contains("\"again\"", history);
        });
    }

    [Theory]
    [InlineData("anthropic")]
    [InlineData("gemini")]
    public async Task Stream_usage_is_reported_once_even_when_provider_counts_are_cumulative(string driver)
    {
        var data = driver == "anthropic"
            ? Event(new { type = "message_start", message = new { id = "m", model = "m", usage = new { input_tokens = 5, cache_read_input_tokens = 3 } } })
                + Event(new { type = "content_block_start", index = 0, content_block = new { type = "text", text = "" } })
                + Event(new { type = "content_block_delta", index = 0, delta = new { type = "text_delta", text = "hello" } })
                + Event(new { type = "content_block_stop", index = 0 })
                + Event(new { type = "message_delta", delta = new { stop_reason = (string?)null }, usage = new { output_tokens = 1 } })
                + Event(new { type = "message_delta", delta = new { stop_reason = "end_turn" }, usage = new { output_tokens = 2 } })
                + Event(new { type = "message_stop" })
            : """
data: {"candidates":[{"content":{"role":"model","parts":[{"text":"hel"}]}}],"usageMetadata":{"promptTokenCount":5,"candidatesTokenCount":1,"totalTokenCount":6}}

data: {"candidates":[{"content":{"role":"model","parts":[{"text":"lo"}]},"finishReason":"STOP"}],"usageMetadata":{"promptTokenCount":5,"candidatesTokenCount":2,"thoughtsTokenCount":1,"totalTokenCount":8}}

""" + "\n";
        using var transport = new Transport(_ => Sse(data));
        using var client = Manager(transport).Chat(new(Provider(driver)));
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in client.GetStreamingResponseAsync([new(ChatRole.User, "hi")])) updates.Add(update);
        Assert.Equal("hello", updates.ToChatResponse().Text);
        Assert.Single(updates.SelectMany(u => u.Contents).OfType<UsageContent>());
        Assert.Equal(driver == "anthropic" ? 10 : 8, updates.ToChatResponse().Usage!.TotalTokenCount);
    }

    [Theory]
    [InlineData("anthropic", true)]
    [InlineData("gemini", true)]
    [InlineData("anthropic", false)]
    [InlineData("gemini", false)]
    [InlineData("openai", true)]
    [InlineData("openai", false)]
    public async Task Provider_errors_fail_over_only_when_transient(string driver, bool transient)
    {
        using var transport = new Transport(request =>
        {
            if (request.Uri.Host == "api.anthropic.com" && driver == "anthropic")
                return Sse(Event(new { type = "error", error = new { type = transient ? "overloaded_error" : "authentication_error", message = "failed" } }));
            if (request.Uri.Host == "generativelanguage.googleapis.com" && driver == "gemini")
                return Sse(Event(new { error = new { code = transient ? 429 : 403, message = "failed" } }));
            if (request.Uri.Host == "api.openai.com" && driver == "openai")
                return Sse(Event(new { error = new { type = transient ? "server_error" : "authentication_error", message = "failed" } }));
            var other = driver == "anthropic" ? "gemini" : "anthropic";
            return Sse(StreamReply(other, TextReply(other, "backup")));
        });
        var fallback = driver == "anthropic" ? "google" : "claude";
        using var client = Manager(transport).Chat(new(Provider(driver), Failover: [new(fallback)]));
        if (transient)
        {
            Assert.Equal("backup", (await client.GetStreamingResponseAsync([new(ChatRole.User, "hi")]).ToChatResponseAsync()).Text);
            Assert.Equal(2, transport.Requests.Count);
        }
        else
        {
            await Assert.ThrowsAsync<HttpRequestException>(() => client.GetStreamingResponseAsync([new(ChatRole.User, "hi")]).ToChatResponseAsync());
            Assert.Single(transport.Requests);
        }
    }

    [Theory]
    [InlineData("anthropic")]
    [InlineData("gemini")]
    public async Task Incomplete_streams_and_invalid_tool_arguments_are_not_successful_turns(string driver)
    {
        var partial = driver == "anthropic"
            ? Event(new { type = "message_start", message = new { id = "m", usage = new { input_tokens = 1 } } })
                + Event(new { type = "content_block_start", index = 0, content_block = new { type = "text", text = "partial" } })
            : """
data: {"candidates":[{"content":{"role":"model","parts":[{"text":"partial"}]}}]}

""" + "\n";
        using var transport = new Transport(_ => Sse(partial));
        using var client = Manager(transport).Chat(new(Provider(driver), Failover: [new(Provider(driver))]));
        await Assert.ThrowsAsync<InvalidDataException>(() => client.GetStreamingResponseAsync([new(ChatRole.User, "hi")]).ToChatResponseAsync());
        Assert.Single(transport.Requests);

        using var malformed = new Transport(_ => Json((driver == "anthropic" ? AnthropicTool : GeminiTool).Replace("{\"a\":1,\"b\":2}", "[]")));
        var invoked = false;
        var agent = new Agent(Manager(malformed)).WithTools([AIFunctionFactory.Create((int a, int b) => { invoked = true; return a + b; }, "sum")]);
        await Assert.ThrowsAsync<JsonException>(() => agent.Prompt("sum", new(Provider(driver))));
        Assert.False(invoked);
    }

    [Fact]
    public async Task Gemini_blocked_prompts_fail_instead_of_returning_an_empty_answer()
    {
        using var transport = new Transport(_ => Json("""{"promptFeedback":{"blockReason":"SAFETY"}}"""));
        using var client = Manager(transport).Chat(new("google"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetResponseAsync([new(ChatRole.User, "hi")]));
    }

    [Theory]
    [InlineData("anthropic")]
    [InlineData("gemini")]
    [InlineData("openai")]
    public async Task A_tool_is_not_executed_when_its_model_step_is_interrupted(string driver)
    {
        var data = StreamReply(driver, ToolReply(driver));
        data = driver switch
        {
            "anthropic" => data.Replace(Event(new { type = "message_stop" }), ""),
            "gemini" => data.Replace(",\"finishReason\":\"STOP\"", ""),
            _ => data.Replace("\"finish_reason\":\"tool_calls\"", "\"finish_reason\":null"),
        };
        using var transport = new Transport(_ => Sse(data));
        var invoked = false;
        var agent = new Agent(Manager(transport)).WithTools([AIFunctionFactory.Create((int a, int b) => { invoked = true; return a + b; }, "sum")]);
        await Assert.ThrowsAsync<InvalidDataException>(() => agent.Stream("sum", new(Provider(driver))).ToChatResponseAsync());
        Assert.False(invoked);
    }

    [Theory]
    [InlineData("anthropic")]
    [InlineData("gemini")]
    [InlineData("openai")]
    public async Task Native_gateways_map_inline_attachments_and_honor_cancellation(string driver)
    {
        using var transport = new Transport(_ => Json(TextReply(driver, "image")));
        using var client = Manager(transport).Chat(new(Provider(driver)));
        await client.GetResponseAsync([new(ChatRole.User, [new TextContent("describe"), new DataContent(new byte[] { 1, 2, 3 }, "image/png")])],
            new ChatOptions { ModelId = "override-model" });
        var body = Assert.Single(transport.Requests).Body.GetRawText();
        Assert.Contains("AQID", body);
        Assert.Contains("image/png", body);
        if (driver == "gemini") Assert.Contains("override-model:generateContent", transport.Requests[0].Uri.ToString());
        else Assert.Contains("\"model\":\"override-model\"", body);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetResponseAsync([new(ChatRole.User, "cancel")], cancellationToken: canceled.Token));
        Assert.Single(transport.Requests);
    }

    [Theory]
    [InlineData("gpt")]
    [InlineData("compatible")]
    public async Task OpenAI_gateway_maps_strict_schemas_tool_choice_options_and_optional_auth(string provider)
    {
        using var transport = new Transport(_ => Json(TextReply("openai", """{"score":8,"comment":null}""")));
        var options = new ChatOptions
        {
            Instructions = "Return JSON.", MaxOutputTokens = 300, Seed = 7, FrequencyPenalty = .1f, PresencePenalty = .2f,
            Reasoning = new() { Effort = ReasoningEffort.Low }, ToolMode = ChatToolMode.RequireSpecific("sum"), AllowMultipleToolCalls = false,
        };
        var agent = new Agent(Manager(transport)).WithTools([AIFunctionFactory.Create((int a, int b) => a + b, "sum")]);
        var response = await agent.Structured<Review>("Review", new(provider), options);
        Assert.Equal(8, response.Value.Score);
        var sent = Assert.Single(transport.Requests);
        Assert.Equal(provider == "gpt" ? "https://api.openai.com/v1/chat/completions" : "https://local.test/v1/chat/completions", sent.Uri.ToString());
        Assert.Equal(provider == "gpt" ? "Bearer openai-secret" : null, sent.Headers.GetValueOrDefault("Authorization"));
        Assert.Equal(300, sent.Body.GetProperty(provider == "gpt" ? "max_completion_tokens" : "max_tokens").GetInt32());
        Assert.Equal("low", sent.Body.GetProperty("reasoning_effort").GetString());
        Assert.Equal("sum", sent.Body.GetProperty("tool_choice").GetProperty("function").GetProperty("name").GetString());
        Assert.False(sent.Body.GetProperty("parallel_tool_calls").GetBoolean());
        Assert.Equal("Return JSON.", sent.Body.GetProperty("messages")[0].GetProperty("content").GetString());
        var schema = sent.Body.GetProperty("response_format").GetProperty("json_schema");
        Assert.True(schema.GetProperty("strict").GetBoolean());
        Assert.False(schema.GetProperty("schema").GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(2, schema.GetProperty("schema").GetProperty("required").GetArrayLength());
        Assert.Equal(3, response.Response.Usage!.CachedInputTokenCount);
        Assert.Equal(1, response.Response.Usage.ReasoningTokenCount);
    }

    [Fact]
    public async Task A_stalled_response_body_obeys_the_HTTP_timeout_and_can_fail_over()
    {
        using var transport = new Transport(request =>
        {
            if (request.Uri.Host != "api.openai.com") return Json(TextReply("anthropic", "backup"));
            return new(HttpStatusCode.OK) { Content = new StreamContent(new StalledStream()) };
        }) { Timeout = TimeSpan.FromMilliseconds(50) };
        using var client = Manager(transport).Chat(new("gpt", Failover: [new("claude")]));
        var response = await client.GetResponseAsync([new(ChatRole.User, "hi")]).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("backup", response.Text);
        Assert.Equal(2, transport.Requests.Count);
    }

    sealed class StalledStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    sealed class CustomGateway : IAiGateway
    {
        public List<(string Provider, string? Model, string? Tenant)> Created { get; } = [];
        public int Disposed { get; private set; }
        public IChatClient CreateChatClient(string provider, IConfigurationSection configuration, string? model = null)
        {
            Created.Add((provider, model, configuration["tenant"]));
            return new TrackingClient(new AiFake().Respond(provider).Chat(), () => Disposed++);
        }
    }

    sealed class TrackingClient(IChatClient inner, Action dispose) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            inner.GetResponseAsync(messages, options, cancellationToken);
        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            inner.GetStreamingResponseAsync(messages, options, cancellationToken);
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { inner.Dispose(); dispose(); }
    }

    [Fact]
    public async Task Custom_gateway_drivers_receive_each_named_configuration_and_own_their_clients()
    {
        var gateway = new CustomGateway();
        using var services = new ServiceCollection().AddKeyedSingleton<IAiGateway>("company", gateway).BuildServiceProvider();
        using var transport = new Transport(_ => throw new InvalidOperationException("Unexpected native HTTP."));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ai:providers:team-a:driver"] = "company", ["ai:providers:team-a:tenant"] = "a",
            ["ai:providers:team-b:driver"] = "company", ["ai:providers:team-b:tenant"] = "b",
        }).Build();
        var manager = new AiManager(configuration, transport, services);
        using var a = manager.Chat(new("team-a", "custom-model"));
        using var b = manager.Chat(new("team-b"));
        Assert.Equal("team-a", (await a.GetResponseAsync([new(ChatRole.User, "a")])).Text);
        Assert.Equal("team-b", (await b.GetStreamingResponseAsync([new(ChatRole.User, "b")]).ToChatResponseAsync()).Text);
        Assert.Equal(("team-a", "custom-model", "a"), gateway.Created[0]);
        Assert.Equal(("team-b", null, "b"), gateway.Created[1]);
        Assert.Equal(2, gateway.Disposed);
    }
}
