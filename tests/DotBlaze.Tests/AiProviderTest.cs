using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using DotBlaze.ArtificialIntelligence;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

public partial class AiProviderTest
{
    sealed record Request(string Method, Uri Uri, string Body, string? ContentType, string? Authorization, Dictionary<string, string> Headers);

    sealed class HttpStub(Func<Request, HttpResponseMessage> respond) : HttpMessageHandler, IHttpClientFactory
    {
        public List<Request> Requests { get; } = [];
        public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(100);
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { Timeout = Timeout };
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var saved = new Request(request.Method.Method, request.RequestUri!, request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken),
                request.Content?.Headers.ContentType?.ToString(), request.Headers.Authorization?.ToString(),
                request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase));
            Requests.Add(saved);
            return respond(saved);
        }
    }

    static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    const string Reply = """{"id":"chat-1","object":"chat.completion","created":1,"model":"test-model","choices":[{"index":0,"message":{"role":"assistant","content":"Hello"},"finish_reason":"stop"}],"usage":{"prompt_tokens":4,"completion_tokens":2,"total_tokens":6}}""";

    static AiManager Manager(HttpStub http, IServiceProvider? services = null) => new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ai:default"] = "local",
        ["ai:providers:local:driver"] = "openai-compatible",
        ["ai:providers:local:url"] = "https://local.test/v1",
        ["ai:providers:local:key"] = "test-key",
        ["ai:providers:local:headers:X-Tenant"] = "team-a",
        ["ai:providers:local:models:text"] = "primary-model",
        ["ai:providers:local:models:images"] = "image-model",
        ["ai:providers:local:models:audio"] = "speech-model",
        ["ai:providers:local:models:transcription"] = "stt-model",
        ["ai:providers:local:models:embeddings"] = "embedding-model",
        ["ai:providers:local:retry:delay"] = "0",
        ["ai:providers:backup:driver"] = "openai-compatible",
        ["ai:providers:backup:url"] = "https://backup.test/v1",
        ["ai:providers:backup:models:text"] = "backup-model",
        ["ai:providers:backup:models:embeddings"] = "backup-embedding",
        ["ai:providers:backup:retry:delay"] = "0",
        ["ai:providers:cohere:key"] = "cohere-key",
    }).Build(), http, services ?? new ServiceCollection().BuildServiceProvider());

    [Fact]
    public async Task Chat_uses_configuration_preserves_options_and_records_usage()
    {
        using var http = new HttpStub(_ => Json(Reply));
        using var services = new ServiceCollection().AddSingleton<InstrumentationHub>().BuildServiceProvider();
        var recorded = new List<AiUsageRecorded>();
        using var listener = services.GetRequiredService<InstrumentationHub>().Listen<AiUsageRecorded>(recorded.Add);
        using var chat = Manager(http, services).Chat();
        var options = new ChatOptions { Temperature = .2f };
        var response = await chat.GetResponseAsync([new(ChatRole.System, "help"), new(ChatRole.User, "hi")], options);
        Assert.Equal("Hello", response.Text);
        var request = Assert.Single(http.Requests);
        Assert.Equal("/v1/chat/completions", request.Uri.AbsolutePath);
        Assert.Equal("Bearer test-key", request.Authorization);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("primary-model", body.RootElement.GetProperty("model").GetString());
        Assert.Equal(2, body.RootElement.GetProperty("messages").GetArrayLength());
        Assert.Null(options.ModelId);
        Assert.Equal(6, Assert.Single(recorded).Usage!.TotalTokenCount);
    }

    [Theory]
    [InlineData(429, true)]
    [InlineData(503, true)]
    [InlineData(401, false)]
    [InlineData(400, false)]
    public async Task Failover_only_retries_transient_errors_and_uses_the_fallback_model(int status, bool succeeds)
    {
        using var http = new HttpStub(request => request.Uri.Host == "local.test"
            ? new((HttpStatusCode)status) { Content = JsonContent.Create(new { error = new { message = "failed", type = "test" } }) }
            : Json(Reply));
        using var chat = Manager(http).Chat(new(Failover: [new("backup")]));
        if (succeeds)
        {
            Assert.Equal("Hello", (await chat.GetResponseAsync([new(ChatRole.User, "hi")], new() { ModelId = "primary-override" })).Text);
            // Two retries on the primary provider, then failover.
            Assert.Equal(4, http.Requests.Count);
            Assert.Equal(3, http.Requests.Count(r => r.Uri.Host == "local.test"));
            Assert.Contains("\"backup-model\"", http.Requests[3].Body);
        }
        else
        {
            await Assert.ThrowsAsync<HttpRequestException>(() => chat.GetResponseAsync([new(ChatRole.User, "hi")]));
            Assert.Single(http.Requests);
        }
    }

    sealed class StreamingClient(bool partial) : IChatClient
    {
        public bool Disposed { get; private set; }
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (partial) yield return new(ChatRole.Assistant, "partial");
            await Task.CompletedTask;
            throw new HttpRequestException("unavailable", null, HttpStatusCode.ServiceUnavailable);
        }
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() => Disposed = true;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Streaming_fails_over_only_before_the_first_update_and_does_not_dispose_DI_clients(bool partial)
    {
        var primary = new StreamingClient(partial);
        var fake = new AiFake().Respond("fallback");
        using var services = new ServiceCollection().AddKeyedSingleton<IChatClient>("local", primary)
            .AddKeyedSingleton<IChatClient>("backup", fake.Chat()).BuildServiceProvider();
        using var http = new HttpStub(_ => throw new InvalidOperationException("Unexpected HTTP."));
        using var chat = Manager(http, services).Chat(new(Failover: [new("backup")]));
        var chunks = new List<string>();
        async Task Read() { await foreach (var update in chat.GetStreamingResponseAsync([new(ChatRole.User, "hi")])) chunks.Add(update.Text); }
        if (partial)
        {
            await Assert.ThrowsAsync<HttpRequestException>(Read);
            Assert.Equal(["partial"], chunks);
            fake.AssertNothingCalled();
        }
        else
        {
            await Read();
            Assert.Contains("fallback", string.Concat(chunks));
            fake.AssertCalled("stream");
        }
        Assert.False(primary.Disposed);
    }

    [Fact]
    public async Task OpenAI_compatible_stream_reads_SSE_deltas_and_usage()
    {
        using var http = new HttpStub(_ => new(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                data: {"id":"chat-1","object":"chat.completion.chunk","created":1,"model":"test","choices":[{"index":0,"delta":{"role":"assistant","content":"Hi"},"finish_reason":null}]}

                data: {"id":"chat-1","object":"chat.completion.chunk","created":1,"model":"test","choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}

                data: {"id":"chat-1","object":"chat.completion.chunk","created":1,"model":"test","choices":[],"usage":{"prompt_tokens":1,"completion_tokens":1,"total_tokens":2}}

                data: [DONE]

                """, Encoding.UTF8, "text/event-stream"),
        });
        using var chat = Manager(http).Chat();
        var response = await chat.GetStreamingResponseAsync([new(ChatRole.User, "hello")]).ToChatResponseAsync();
        Assert.Equal("Hi", response.Text);
        Assert.Equal(2, response.Usage!.TotalTokenCount);
        Assert.Contains("\"stream\":true", Assert.Single(http.Requests).Body);
    }

    [Fact]
    public async Task Media_and_embeddings_use_the_expected_wire_formats()
    {
        using var http = new HttpStub(request => request.Uri.AbsolutePath switch
        {
            "/v1/images/generations" => Json("""{"data":[{"b64_json":"AQID"}]}"""),
            "/v1/audio/speech" => new(HttpStatusCode.OK) { Content = new ByteArrayContent([4, 5, 6]) },
            "/v1/audio/transcriptions" => Json("""{"text":"spoken words"}"""),
            "/v1/embeddings" => Json("""{"model":"embed","data":[{"index":1,"embedding":[0.3,0.4]},{"index":0,"embedding":[0.1,0.2]}],"usage":{"prompt_tokens":3,"total_tokens":3}}"""),
            _ => throw new InvalidOperationException(request.Uri.ToString()),
        });
        var ai = Manager(http);
        Assert.Equal(new byte[] { 1, 2, 3 }, (await ai.Generate(new GenerateImages("cat", Quality: "high"))).Value[0].Data);
        Assert.Equal(new byte[] { 4, 5, 6 }, (await ai.Generate(new GenerateSpeech("hello", Instructions: "Speak softly."))).Value);
        Assert.Equal("spoken words", (await ai.Generate(new TranscribeAudio([1, 2], "voice.wav", "en"))).Value);
        var embeddings = await ai.Generate(new GenerateEmbeddings(["first", "second"], 2));
        Assert.Equal(.1f, embeddings.Value[0][0]);
        Assert.Equal(3, embeddings.Usage!.InputTokenCount);
        Assert.Contains("multipart/form-data", http.Requests[2].ContentType);
        Assert.Contains("voice.wav", http.Requests[2].Body);
        Assert.Contains("stt-model", http.Requests[2].Body);
        using var body = JsonDocument.Parse(http.Requests[3].Body);
        Assert.Equal(2, body.RootElement.GetProperty("dimensions").GetInt32());
        Assert.All(http.Requests, r => Assert.Equal("Bearer test-key", r.Authorization));
        Assert.Contains("\"quality\":\"high\"", http.Requests[0].Body);
        Assert.Contains("\"instructions\":\"Speak softly.\"", http.Requests[1].Body);
    }

    [Fact]
    public async Task Cohere_reranks_and_invalid_embedding_indexes_are_rejected()
    {
        using var http = new HttpStub(r => r.Uri.Host == "api.cohere.com"
            ? Json("""{"results":[{"index":1,"relevance_score":0.9},{"index":0,"relevance_score":0.1}]}""")
            : Json("""{"data":[{"index":1,"embedding":[0.1]}]}"""));
        var ai = Manager(http);
        var result = await ai.Generate(new RerankDocuments("match", ["wrong", "right"], 2), new("cohere"));
        Assert.Equal("right", result.Value[0].Document);
        Assert.Equal("https://api.cohere.com/v2/rerank", http.Requests[0].Uri.ToString());
        Assert.Contains("\"top_n\":2", http.Requests[0].Body);
        Assert.Equal("Bearer cohere-key", http.Requests[0].Authorization);
        await Assert.ThrowsAsync<JsonException>(() => ai.Generate(new GenerateEmbeddings(["one"])));
    }

    [Fact]
    public async Task Files_and_vector_stores_cover_upload_lookup_search_and_deletion()
    {
        using var http = new HttpStub(request =>
        {
            if (request.Method == "DELETE") return Json("""{"deleted":true}""");
            if (request.Uri.AbsolutePath.EndsWith("/content")) return new(HttpStatusCode.OK) { Content = new ByteArrayContent([7, 8]) };
            if (request.Uri.AbsolutePath.EndsWith("/search"))
                return Json("""{"data":[{"file_id":"file-1","filename":"notes.txt","score":0.9,"content":[{"type":"text","text":"relevant"}]}]}""");
            if (request.Uri.AbsolutePath == "/v1/vector_stores/store-1/files") return Json("""{"id":"file-1","status":"in_progress"}""");
            if (request.Uri.AbsolutePath.StartsWith("/v1/vector_stores")) return Json("""{"id":"store-1","name":"Notes","status":"completed"}""");
            return Json("""{"id":"file-1","filename":"notes.txt","bytes":2,"purpose":"assistants"}""");
        });
        var ai = Manager(http);
        Assert.Equal("file-1", (await ai.Generate(new UploadAiFile([7, 8], "notes.txt"))).Value.Id);
        Assert.Equal(2, (await ai.Generate(new GetAiFile("file-1"))).Value.Bytes);
        Assert.Equal(new byte[] { 7, 8 }, (await ai.Generate(new DownloadAiFile("file-1"))).Value);
        Assert.Equal("store-1", (await ai.Generate(new CreateVectorStore("Notes", ["file-1"]))).Value.Id);
        Assert.Equal("completed", (await ai.Generate(new GetVectorStore("store-1"))).Value.Status);
        Assert.Equal("in_progress", (await ai.Generate(new AddVectorStoreFile("store-1", "file-1"))).Value.Status);
        Assert.Equal("relevant", (await ai.Generate(new SearchVectorStore("store-1", "question"))).Value[0].Text);
        Assert.True((await ai.Generate(new RemoveVectorStoreFile("store-1", "file-1"))).Value);
        Assert.True((await ai.Generate(new DeleteVectorStore("store-1"))).Value);
        Assert.True((await ai.Generate(new DeleteAiFile("file-1"))).Value);
        Assert.Equal(10, http.Requests.Count);
        Assert.Contains("notes.txt", http.Requests[0].Body);
        Assert.Contains("\"file_ids\":[\"file-1\"]", http.Requests[3].Body);
    }

    [Fact]
    public async Task Cancellation_validation_and_storage_failures_never_send_to_another_provider()
    {
        using var http = new HttpStub(_ => new(HttpStatusCode.ServiceUnavailable));
        var ai = Manager(http);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ai.Generate(new GenerateEmbeddings([])));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ai.Generate(new GenerateImages("hi"), cancellationToken: canceled.Token));
        Assert.Empty(http.Requests);
        await Assert.ThrowsAsync<HttpRequestException>(() => ai.Generate(new DeleteAiFile("file-1"), new(Failover: [new("backup")])));
        // Deleting a known ID is repeatable, so it is retried, but never on another provider.
        Assert.Equal(3, http.Requests.Count);
        Assert.All(http.Requests, r => Assert.Equal("local.test", r.Uri.Host));
    }

    [Fact]
    public async Task Media_failover_records_the_successful_provider_and_its_model()
    {
        using var http = new HttpStub(request => request.Uri.Host == "local.test" ? new(HttpStatusCode.TooManyRequests)
            : Json("""{"data":[{"index":0,"embedding":[0.1,0.2]}]}"""));
        var response = await Manager(http).Generate(new GenerateEmbeddings(["hello"]), new(Failover: [new("backup")]));
        Assert.Equal("backup", response.Provider);
        Assert.Equal("backup-embedding", response.Model);
        Assert.Equal(4, http.Requests.Count);
        Assert.Contains("\"backup-embedding\"", http.Requests[3].Body);
    }
}
