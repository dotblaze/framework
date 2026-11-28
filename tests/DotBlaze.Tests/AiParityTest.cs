using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using DotBlaze.ArtificialIntelligence;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using AiImage = DotBlaze.ArtificialIntelligence.Image;

namespace DotBlaze.Tests;

/// <summary>Agent configuration attributes, lifecycle events, callbacks, extra providers, and Laravel AI SDK parity features.</summary>
[Collection("database")]
public class AiParityTest
{
    static Task<TestApp> App() => TestApp.Create(configure: services =>
        new AiServiceProvider().Register(services, new ConfigurationBuilder().Build()));

    [Provider("local", "backup")]
    [Model("configured-model")]
    [Temperature(0.2)]
    [MaxTokens(321)]
    [MaxSteps(3)]
    [Timeout(30)]
    public sealed class ConfiguredAgent : Agent<ConfiguredAgent>;

    [UseCheapestModel]
    [CachePrompt]
    public sealed class CheapAgent : Agent<CheapAgent>;

    public sealed class ToolAgent : Agent<ToolAgent>
    {
        public override IEnumerable<AITool> Tools() => [AIFunctionFactory.Create((int a, int b) => a + b, "sum")];
    }

    [Fact]
    public async Task Agent_attributes_supply_provider_failover_model_and_chat_defaults()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var fake = ConfiguredAgent.Fake("one", "two");
            var agent = ConfiguredAgent.Make();
            Assert.Equal(3, agent.MaxToolSteps);
            Assert.Equal(TimeSpan.FromSeconds(30), agent.Timeout);
            await agent.Prompt("hello");
            ConfiguredAgent.AssertPrompted(p => p.Options is { Provider: "local", Model: "configured-model" }
                && p.Options.Failover!.Single().Provider == "backup");
            var options = ((AiChatInput)fake.Calls[0].Input).Options!;
            Assert.Equal(0.2f, options.Temperature);
            Assert.Equal(321, options.MaxOutputTokens);

            // Call arguments win over attributes.
            await ConfiguredAgent.Make().Prompt("again", provider: "other", model: "explicit",
                chatOptions: new ChatOptions { Temperature = 0.9f });
            ConfiguredAgent.AssertPrompted(p => p.Options is { Provider: "other", Model: "explicit" });
            Assert.Equal(0.9f, ((AiChatInput)fake.Calls[1].Input).Options!.Temperature);

            CheapAgent.Fake("cheap");
            await CheapAgent.Make().Prompt("hi");
            CheapAgent.AssertPrompted(p => p.Options?.Tier == AiModelTier.Cheapest);
        });
    }

    [Fact]
    public async Task Model_tiers_resolve_configured_or_built_in_models_and_prompt_caching_reaches_anthropic()
    {
        var transport = new Transport(_ => Json("""
            {"id":"msg_1","model":"m","content":[{"type":"text","text":"ok"}],"stop_reason":"end_turn","usage":{"input_tokens":10,"output_tokens":2,"cache_read_input_tokens":4}}
            """));
        var manager = Manager(transport, new()
        {
            ["ai:providers:claude:driver"] = "anthropic",
            ["ai:providers:claude:key"] = "secret",
            ["ai:providers:tuned:driver"] = "anthropic",
            ["ai:providers:tuned:key"] = "secret",
            ["ai:providers:tuned:models:smartest"] = "my-smart-model",
        });
        using (var chat = manager.Chat(new AiOptions("claude") { Tier = AiModelTier.Cheapest }))
            await chat.GetResponseAsync("hi", new ChatOptions { AdditionalProperties = new() { [AiChatOptions.CachePrompt] = true } });
        using (var chat = manager.Chat(new AiOptions("tuned") { Tier = AiModelTier.Smartest }))
            await chat.GetResponseAsync("hi");
        using (var chat = manager.Chat(new AiOptions("claude", "explicit") { Tier = AiModelTier.Smartest }))
            await chat.GetResponseAsync("hi");

        Assert.Equal("claude-haiku-5-5", transport.Requests[0].Json.GetProperty("model").GetString());
        Assert.Equal("ephemeral", transport.Requests[0].Json.GetProperty("cache_control").GetProperty("type").GetString());
        Assert.Equal("my-smart-model", transport.Requests[1].Json.GetProperty("model").GetString());
        Assert.False(transport.Requests[1].Json.TryGetProperty("cache_control", out _));
        Assert.Equal("explicit", transport.Requests[2].Json.GetProperty("model").GetString());
    }

    [Fact]
    public async Task Anthropic_resumes_paused_server_tool_turns()
    {
        var replies = new Queue<string>([
            """{"id":"msg_1","model":"m","content":[{"type":"text","text":"Searching. "}],"stop_reason":"pause_turn","usage":{"input_tokens":5,"output_tokens":1}}""",
            """{"id":"msg_2","model":"m","content":[{"type":"text","text":"Found it."}],"stop_reason":"end_turn","usage":{"input_tokens":7,"output_tokens":2}}""",
        ]);
        var transport = new Transport(_ => Json(replies.Dequeue()));
        var manager = Manager(transport, new() { ["ai:providers:claude:driver"] = "anthropic", ["ai:providers:claude:key"] = "k" });
        using var chat = manager.Chat(new AiOptions("claude"));
        var response = await chat.GetResponseAsync("search");
        Assert.Equal(["Searching. ", "Found it."], response.Messages.Select(m => m.Text));
        Assert.Equal(ChatFinishReason.Stop, response.FinishReason);
        Assert.Equal(12, response.Usage!.InputTokenCount);
        var resent = transport.Requests[1].Json.GetProperty("messages");
        Assert.Equal("assistant", resent[resent.GetArrayLength() - 1].GetProperty("role").GetString());
    }

    [Fact]
    public async Task Anthropic_resumes_paused_turns_while_streaming()
    {
        static string Stream(string id, string text, string stop) => string.Concat(new object[]
        {
            new { type = "message_start", message = new { id, model = "m", usage = new { input_tokens = 3 } } },
            new { type = "content_block_start", index = 0, content_block = new { type = "text", text = "" } },
            new { type = "content_block_delta", index = 0, delta = new { type = "text_delta", text } },
            new { type = "content_block_stop", index = 0 },
            new { type = "message_delta", delta = new { stop_reason = stop }, usage = new { output_tokens = 1 } },
            new { type = "message_stop" },
        }.Select(e => "data: " + JsonSerializer.Serialize(e) + "\n\n"));
        var replies = new Queue<string>([Stream("a", "Working. ", "pause_turn"), Stream("b", "Done.", "end_turn")]);
        var transport = new Transport(_ => new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent(replies.Dequeue(), Encoding.UTF8, "text/event-stream") });
        var manager = Manager(transport, new() { ["ai:providers:claude:driver"] = "anthropic", ["ai:providers:claude:key"] = "k" });
        using var chat = manager.Chat(new AiOptions("claude"));
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in chat.GetStreamingResponseAsync("go")) updates.Add(update);
        Assert.Equal("Working. Done.", string.Concat(updates.Select(u => u.Text)));
        Assert.Equal([ChatFinishReason.Stop], updates.Where(u => u.FinishReason is not null).Select(u => u.FinishReason!.Value));
        Assert.Equal(2, transport.Requests.Count);
    }

    [Fact]
    public async Task Agents_dispatch_prompt_stream_and_tool_events_with_one_invocation_id()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var events = Event.Fake();
            var fake = ToolAgent.Fake();
            fake.Respond(new ChatResponse(new ChatMessage(ChatRole.Assistant,
                [new FunctionCallContent("call-1", "sum", new Dictionary<string, object?> { ["a"] = 2, ["b"] = 3 })])));
            fake.Respond("five");
            var response = await ToolAgent.Make().Prompt("add");

            var prompting = Assert.Single(events.Dispatched<PromptingAgent>());
            Assert.Equal(typeof(ToolAgent).FullName, prompting.Agent);
            Assert.Equal(response.InvocationId, prompting.InvocationId);
            events.AssertDispatched<InvokingTool>(e => e.Tool == "sum" && e.InvocationId == response.InvocationId);
            events.AssertDispatched<ToolInvoked>(e => e.Tool == "sum" && ((JsonElement)e.Result!).GetInt32() == 5);
            events.AssertDispatched<AgentPrompted>(e => e.Response.Text == "five" && e.Prompt == "add");

            fake.RespondStream([new ChatResponseUpdate(ChatRole.Assistant, "streamed")]);
            await ToolAgent.Make().Stream("go").Collect();
            events.AssertDispatched<StreamingAgent>(e => e.Prompt == "go");
            events.AssertDispatched<AgentStreamed>(e => e.Response.Text == "streamed");

            AiImage.Fake([1, 2, 3]);
            await AiImage.Of("sunrise").Generate();
            events.AssertDispatched<GeneratingImage>(e => e.Request.Prompt == "sunrise");
            events.AssertDispatched<ImageGenerated>(e => e.Response.Value[0].Data!.Length == 3);
        });
    }

    [Fact]
    public async Task Streams_run_then_after_completion_and_catch_on_failure()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var fake = ToolAgent.Fake();
            fake.RespondStream([new ChatResponseUpdate(ChatRole.Assistant, "Hel"), new ChatResponseUpdate(ChatRole.Assistant, "lo")]);
            AgentResponse? completed = null;
            var text = new StringBuilder();
            await foreach (var update in ToolAgent.Make().Stream("hi").Then(r => completed = r))
            {
                Assert.Null(completed);
                text.Append(update.Text);
            }
            Assert.Equal("Hello", text.ToString());
            Assert.Equal("Hello", completed!.Text);

            Exception? caught = null;
            // The strict fake has no scripted response left, so the stream fails.
            await Assert.ThrowsAnyAsync<Exception>(() => ToolAgent.Make().Stream("fails").Catch(e => caught = e).Collect());
            Assert.NotNull(caught);
        });
    }

    public sealed class RecordResponse : IAgentResponseHandler
    {
        public static ConcurrentQueue<string> Seen { get; } = new();
        public Task Handle(AgentResponse response) { Seen.Enqueue(response.Text); return Task.CompletedTask; }
    }

    public sealed class RecordFailure : IAgentFailureHandler
    {
        public static ConcurrentQueue<string> Seen { get; } = new();
        public Task Handle(Exception exception) { Seen.Enqueue(exception.Message); return Task.CompletedTask; }
    }

    [Fact]
    public async Task Queued_agents_run_then_and_catch_handlers_on_the_worker()
    {
        var app = await App();
        await app.Run(async () =>
        {
            ToolAgent.Fake("queued-then");
            await ToolAgent.Make().Queue("work").Then<RecordResponse>().Catch<RecordFailure>().OnConnection("sync");
            Assert.Contains("queued-then", RecordResponse.Seen);

            var queue = Queue.Fake();
            await ToolAgent.Make().Queue("later").Then<RecordResponse>().Catch<RecordFailure>();
            queue.AssertPushed<QueuedAgent>(job => job.ThenHandlers.Single() == typeof(RecordResponse).AssemblyQualifiedName
                && job.CatchHandlers.Single() == typeof(RecordFailure).AssemblyQualifiedName);
            var job = new QueuedAgent<ToolAgent> { CatchHandlers = [typeof(RecordFailure).AssemblyQualifiedName!] };
            await job.Failed(new InvalidOperationException("boom-handler"));
            Assert.Contains("boom-handler", RecordFailure.Seen);
        });
    }

    [Fact]
    public async Task Classification_answers_booleans_choices_and_scores_with_probabilities()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var fake = Classification.Fake();
            fake.Respond("""{"choice":"yes","probabilities":[{"option":"yes","probability":0.6},{"option":"no","probability":0.2}]}""");
            fake.Respond("""{"choice":"billing","probabilities":[{"option":"billing","probability":0.7},{"option":"bug","probability":0.3}]}""");
            fake.Respond("""{"choice":"4","probabilities":[{"option":"4","probability":0.9},{"option":"5","probability":0.1}]}""");
            fake.Respond("""{"choice":"maybe","probabilities":[]}""");

            var spam = await Classification.Of("Win a prize!").Boolean("Is this spam?");
            Assert.True(spam.Value);
            Assert.Equal(0.75, spam.Confidence, 3);
            var topic = await Classification.Of("I was charged twice").Choice("Which team?", ["billing", "bug"]);
            Assert.Equal("billing", (string)topic);
            Assert.Equal(1.0, topic.Probabilities.Values.Sum(), 3);
            var score = await Classification.Of("Great service").Score("How positive?", 1, 5);
            Assert.Equal(4, score.Value);
            await Assert.ThrowsAsync<JsonException>(() => Classification.Of("x").Boolean("?"));
            await Assert.ThrowsAsync<ArgumentException>(() => Classification.Of("x").Choice("?", ["only"]));
        });
    }

    [Fact]
    public void Configured_prices_estimate_cost()
    {
        var manager = Manager(new Transport(_ => throw new InvalidOperationException()), new()
        {
            ["ai:providers:gpt:driver"] = "openai",
            ["ai:providers:gpt:pricing:gpt-test:input"] = "2",
            ["ai:providers:gpt:pricing:gpt-test:output"] = "8",
            ["ai:providers:gpt:pricing:gpt-test:cached_input"] = "0.5",
        });
        var usage = new UsageDetails { InputTokenCount = 1_000_000, CachedInputTokenCount = 200_000, OutputTokenCount = 500_000 };
        Assert.Equal(1.6m + 0.1m + 4m, manager.EstimateCost("gpt", "gpt-test", usage));
        Assert.Null(manager.EstimateCost("gpt", "unpriced", usage));
    }

    [Theory]
    [InlineData("xai", "https://api.x.ai/v1/chat/completions", "grok-4", "Authorization", "Bearer k")]
    [InlineData("groq", "https://api.groq.com/openai/v1/chat/completions", "llama-3.3-70b-versatile", "Authorization", "Bearer k")]
    [InlineData("mistral", "https://api.mistral.ai/v1/chat/completions", "mistral-medium-latest", "Authorization", "Bearer k")]
    [InlineData("deepseek", "https://api.deepseek.com/v1/chat/completions", "deepseek-chat", "Authorization", "Bearer k")]
    [InlineData("azure", "https://contoso.openai.azure.com/openai/v1/chat/completions", "my-deployment", "api-key", "k")]
    public async Task Chat_completion_presets_use_their_endpoints_credentials_and_models(string driver, string url, string model, string header, string value)
    {
        var transport = new Transport(_ => Json("""{"id":"c1","model":"m","choices":[{"index":0,"message":{"role":"assistant","content":"hi"},"finish_reason":"stop"}]}"""));
        var settings = new Dictionary<string, string?> { ["ai:providers:p:driver"] = driver, ["ai:providers:p:key"] = "k" };
        if (driver == "azure")
        {
            settings["ai:providers:p:resource"] = "contoso";
            settings["ai:providers:p:models:text"] = "my-deployment";
        }
        using var chat = Manager(transport, settings).Chat(new AiOptions("p"));
        Assert.Equal("hi", (await chat.GetResponseAsync("hello")).Text);
        var sent = Assert.Single(transport.Requests);
        Assert.Equal(url, sent.Uri.ToString());
        Assert.Equal(model, sent.Json.GetProperty("model").GetString());
        Assert.Equal(value, sent.Headers[header]);
    }

    [Fact]
    public async Task Presets_require_keys_and_azure_requires_an_endpoint()
    {
        var transport = new Transport(_ => throw new InvalidOperationException());
        var missingKey = Manager(transport, new() { ["ai:providers:p:driver"] = "groq" });
        if (Environment.GetEnvironmentVariable("GROQ_API_KEY") is null)
            await Assert.ThrowsAsync<InvalidOperationException>(() => missingKey.Chat(new AiOptions("p")).GetResponseAsync("x"));
        var azure = Manager(transport, new() { ["ai:providers:p:driver"] = "azure", ["ai:providers:p:key"] = "k", ["ai:providers:p:models:text"] = "d" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => azure.Chat(new AiOptions("p")).GetResponseAsync("x"));
        var unsafeName = Manager(transport, new() { ["ai:providers:p:driver"] = "azure", ["ai:providers:p:key"] = "k", ["ai:providers:p:resource"] = "a.b/c", ["ai:providers:p:models:text"] = "d" });
        await Assert.ThrowsAsync<ArgumentException>(() => unsafeName.Chat(new AiOptions("p")).GetResponseAsync("x"));
    }

    [Fact]
    public async Task ElevenLabs_generates_speech_and_diarized_transcripts()
    {
        var transport = new Transport(sent => sent.Uri.AbsolutePath.EndsWith("speech-to-text")
            ? Json("""
                {"text":"Hi there. Hello.","words":[
                 {"text":"Hi","start":0.0,"end":0.3,"type":"word","speaker_id":"speaker_0"},
                 {"text":" ","start":0.3,"end":0.3,"type":"spacing","speaker_id":"speaker_0"},
                 {"text":"there.","start":0.3,"end":0.6,"type":"word","speaker_id":"speaker_0"},
                 {"text":"(laughs)","start":0.6,"end":0.7,"type":"audio_event"},
                 {"text":"Hello.","start":0.8,"end":1.2,"type":"word","speaker_id":"speaker_1"}]}
                """)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([9, 9]) });
        var manager = Manager(transport, new() { ["ai:providers:voice:driver"] = "elevenlabs", ["ai:providers:voice:key"] = "xi" });

        var speech = await manager.Generate(new GenerateSpeech("Hello", "voice-123"), new AiOptions("voice"));
        Assert.Equal([9, 9], speech.Value);
        Assert.Equal("https://api.elevenlabs.io/v1/text-to-speech/voice-123?output_format=mp3_44100_128", transport.Requests[0].Uri.ToString());
        Assert.Equal("xi", transport.Requests[0].Headers["xi-api-key"]);
        Assert.Equal("eleven_multilingual_v2", transport.Requests[0].Json.GetProperty("model_id").GetString());

        var transcript = await manager.Generate(new TranscribeSpeakers([1, 2], "call.mp3"), new AiOptions("voice"));
        Assert.Contains("name=diarize", transport.Requests[1].Body);
        Assert.Contains("scribe_v1", transport.Requests[1].Body);
        Assert.Equal(["speaker_0: Hi there.", "speaker_1: Hello."], transcript.Value.Segments.Select(s => $"{s.Speaker}: {s.Text}"));
        await Assert.ThrowsAsync<ArgumentException>(() => manager.Generate(new GenerateSpeech("Hello"), new AiOptions("voice")));
        await Assert.ThrowsAsync<NotSupportedException>(() => manager.Generate(new GenerateImages("x"), new AiOptions("voice")));
    }

    [Fact]
    public async Task Jina_voyage_and_cohere_embed_and_rerank()
    {
        var transport = new Transport(sent => (sent.Uri.Host, sent.Uri.AbsolutePath) switch
        {
            (_, "/v2/embed") => Json("""{"embeddings":{"float":[[0.1,0.2],[0.3,0.4]]}}"""),
            ("api.voyageai.com", "/v1/rerank") => Json("""{"data":[{"index":1,"relevance_score":0.9},{"index":0,"relevance_score":0.1}]}"""),
            (_, "/v1/rerank" or "/v2/rerank") => Json("""{"results":[{"index":0,"relevance_score":0.2},{"index":1,"relevance_score":0.8}]}"""),
            _ => Json("""{"data":[{"index":1,"embedding":[0.3,0.4]},{"index":0,"embedding":[0.1,0.2]}]}"""),
        });
        var manager = Manager(transport, new()
        {
            ["ai:providers:jina:driver"] = "jina", ["ai:providers:jina:key"] = "j",
            ["ai:providers:voyage:driver"] = "voyageai", ["ai:providers:voyage:key"] = "v",
            ["ai:providers:cohere:driver"] = "cohere", ["ai:providers:cohere:key"] = "c",
        });
        foreach (var provider in new[] { "jina", "voyage", "cohere" })
        {
            var vectors = await manager.Generate(new GenerateEmbeddings(["a", "b"], 2), new AiOptions(provider));
            Assert.Equal([0.1f, 0.2f], vectors.Value[0]);
            var ranked = await manager.Generate(new RerankDocuments("q", ["first", "second"]), new AiOptions(provider));
            Assert.Equal("second", ranked.Value[0].Document);
        }
        Assert.Equal("https://api.jina.ai/v1/embeddings", transport.Requests[0].Uri.ToString());
        Assert.Equal("jina-embeddings-v3", transport.Requests[0].Json.GetProperty("model").GetString());
        Assert.Equal(2, transport.Requests[2].Json.GetProperty("output_dimension").GetInt32());
        Assert.Equal("embed-v4.0", transport.Requests[4].Json.GetProperty("model").GetString());
        Assert.Equal("Bearer c", transport.Requests[4].Headers["Authorization"]);
    }

    [Fact]
    public async Task Gemini_uploads_files_and_manages_file_search_stores()
    {
        var transport = new Transport(sent => sent.Uri.AbsolutePath switch
        {
            "/upload/v1beta/files" => Json("""{"file":{"name":"files/abc","displayName":"notes.txt","sizeBytes":"5"}}"""),
            "/v1beta/fileSearchStores" => Json("""{"name":"fileSearchStores/kb","displayName":"Knowledge"}"""),
            "/v1beta/fileSearchStores/kb:importFile" => Json("""{"name":"operations/1","done":false}"""),
            "/v1beta/fileSearchStores/kb" => Json("""{"name":"fileSearchStores/kb","displayName":"Knowledge","pendingDocumentsCount":"1"}"""),
            _ => Json("{}"),
        });
        var manager = Manager(transport, new() { ["ai:providers:google:driver"] = "gemini", ["ai:providers:google:key"] = "g" });
        var options = new AiOptions("google");

        var file = await manager.Generate(new UploadAiFile(Encoding.UTF8.GetBytes("hello"), "notes.txt"), options);
        Assert.Equal(new AiFile("files/abc", "notes.txt", 5, "gemini"), file.Value);
        Assert.Equal("multipart", transport.Requests[0].Headers["X-Goog-Upload-Protocol"]);
        Assert.Contains("\"display_name\":\"notes.txt\"", transport.Requests[0].Body);

        var store = await manager.Generate(new CreateVectorStore("Knowledge"), options);
        Assert.Equal("completed", store.Value.Status);
        var added = await manager.Generate(new AddVectorStoreFile("fileSearchStores/kb", "files/abc")
            { Attributes = new Dictionary<string, object> { ["tenant"] = "a", ["year"] = 2026 } }, options);
        Assert.Equal("in_progress", added.Status());
        var import = transport.Requests[2].Json;
        Assert.Equal("files/abc", import.GetProperty("fileName").GetString());
        Assert.Equal(2026, import.GetProperty("customMetadata")[1].GetProperty("numericValue").GetDouble());
        Assert.Equal("in_progress", (await manager.Generate(new GetVectorStore("kb"), options)).Value.Status);
        Assert.True((await manager.Generate(new DeleteVectorStore("kb"), options)).Value);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/fileSearchStores/kb?force=true", transport.Requests[^1].Uri.ToString());
        await Assert.ThrowsAsync<NotSupportedException>(() => manager.Generate(new SearchVectorStore("kb", "q"), options));
        await Assert.ThrowsAsync<ArgumentException>(() => manager.Generate(new GetAiFile("../secret"), options));
    }

    // ---- helpers ----

    sealed record Sent(Uri Uri, string Body, Dictionary<string, string> Headers)
    {
        public JsonElement Json => JsonDocument.Parse(Body).RootElement;
    }

    sealed class Transport(Func<Sent, HttpResponseMessage> respond) : HttpMessageHandler, IHttpClientFactory
    {
        public List<Sent> Requests { get; } = [];
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            var sent = new Sent(request.RequestUri!, body,
                request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase));
            Requests.Add(sent);
            return respond(sent);
        }
    }

    static AiManager Manager(Transport transport, Dictionary<string, string?> settings) =>
        new(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), transport, new ServiceCollection().BuildServiceProvider());

    static HttpResponseMessage Json(string value) => new(HttpStatusCode.OK) { Content = new StringContent(value, Encoding.UTF8, "application/json") };
}

static class AiParityTestExtensions
{
    public static string Status(this AiResult<VectorStoreFile> result) => result.Value.Status;
}
