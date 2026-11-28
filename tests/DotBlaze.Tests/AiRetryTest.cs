using System.Net;
using System.Text;
using DotBlaze.ArtificialIntelligence;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

public class AiRetryTest
{
    sealed record Sent(string Method, Uri Uri, string Body);

    sealed class Transport(Func<int, Sent, HttpResponseMessage> respond) : HttpMessageHandler, IHttpClientFactory
    {
        public List<Sent> Requests { get; } = [];
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var sent = new Sent(request.Method.Method, request.RequestUri!, request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
            Requests.Add(sent);
            return respond(Requests.Count, sent);
        }
    }

    const string ChatReply = """{"id":"chat-1","object":"chat.completion","created":1,"model":"m","choices":[{"index":0,"message":{"role":"assistant","content":"Hello"},"finish_reason":"stop"}]}""";
    const string ResponsesReply = """{"id":"resp_1","model":"gpt","status":"completed","output":[{"id":"msg_1","type":"message","role":"assistant","content":[{"type":"output_text","text":"Hello"}]}]}""";

    static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    static HttpResponseMessage Status(int status, string? retryAfter = null, string? retryAfterMs = null)
    {
        var response = new HttpResponseMessage((HttpStatusCode)status)
        {
            Content = new StringContent("""{"error":{"message":"slow down"}}""", Encoding.UTF8, "application/json"),
        };
        if (retryAfter is not null) response.Headers.TryAddWithoutValidation("Retry-After", retryAfter);
        if (retryAfterMs is not null) response.Headers.TryAddWithoutValidation("retry-after-ms", retryAfterMs);
        return response;
    }

    static AiManager Manager(Transport http, Dictionary<string, string?>? extra = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["ai:default"] = "local",
            ["ai:providers:local:driver"] = "openai-compatible",
            ["ai:providers:local:url"] = "https://local.test/v1",
            ["ai:providers:local:models:text"] = "m",
            ["ai:providers:local:models:embeddings"] = "e",
            ["ai:providers:local:retry:delay"] = "0",
            ["ai:providers:backup:driver"] = "openai-compatible",
            ["ai:providers:backup:url"] = "https://backup.test/v1",
            ["ai:providers:backup:models:text"] = "b",
            ["ai:providers:responses:driver"] = "openai",
            ["ai:providers:responses:key"] = "k",
            ["ai:providers:responses:url"] = "https://openai.test/v1",
            ["ai:providers:responses:retry:delay"] = "0",
        };
        foreach (var (key, value) in extra ?? []) values[key] = value;
        return new(new ConfigurationBuilder().AddInMemoryCollection(values).Build(), http, new ServiceCollection().BuildServiceProvider());
    }

    [Theory]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    [InlineData(504)]
    [InlineData(529)]
    public async Task Transient_failures_are_retried_on_the_same_provider_with_the_same_request(int status)
    {
        using var http = new Transport((n, _) => n == 1 ? Status(status) : Json(ChatReply));
        using var chat = Manager(http).Chat();
        Assert.Equal("Hello", (await chat.GetResponseAsync([new(ChatRole.User, "hi")])).Text);
        Assert.Equal(2, http.Requests.Count);
        Assert.Equal(http.Requests[0].Body, http.Requests[1].Body);
        Assert.Contains("\"hi\"", http.Requests[1].Body);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(404)]
    public async Task Client_errors_are_not_retried(int status)
    {
        using var http = new Transport((_, _) => Status(status));
        using var chat = Manager(http).Chat();
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => chat.GetResponseAsync([new(ChatRole.User, "hi")]));
        Assert.Equal((HttpStatusCode)status, error.StatusCode);
        Assert.Single(http.Requests);
    }

    [Fact]
    public async Task Exhausted_retries_surface_the_last_error_then_fail_over()
    {
        using var http = new Transport((_, sent) => sent.Uri.Host == "local.test" ? Status(429) : Json(ChatReply));
        using var alone = Manager(http).Chat();
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => alone.GetResponseAsync([new(ChatRole.User, "hi")]));
        Assert.Equal(HttpStatusCode.TooManyRequests, error.StatusCode);
        Assert.Contains("slow down", error.Message);
        Assert.Equal(3, http.Requests.Count);

        http.Requests.Clear();
        using var withBackup = Manager(http).Chat(new(Failover: [new("backup")]));
        Assert.Equal("Hello", (await withBackup.GetResponseAsync([new(ChatRole.User, "hi")])).Text);
        Assert.Equal(["local.test", "local.test", "local.test", "backup.test"], http.Requests.Select(r => r.Uri.Host));
    }

    [Fact]
    public async Task Times_configures_and_zero_disables_retries()
    {
        using var http = new Transport((_, _) => Status(503));
        using var none = Manager(http, new() { ["ai:providers:local:retry:times"] = "0" }).Chat();
        await Assert.ThrowsAsync<HttpRequestException>(() => none.GetResponseAsync([new(ChatRole.User, "hi")]));
        Assert.Single(http.Requests);

        http.Requests.Clear();
        using var five = Manager(http, new() { ["ai:providers:local:retry:times"] = "5" }).Chat();
        await Assert.ThrowsAsync<HttpRequestException>(() => five.GetResponseAsync([new(ChatRole.User, "hi")]));
        Assert.Equal(6, http.Requests.Count);
    }

    [Theory]
    [InlineData("times", "-1")]
    [InlineData("times", "11")]
    [InlineData("delay", "-1")]
    [InlineData("max_delay", "soon")]
    public async Task Invalid_retry_configuration_is_rejected(string key, string value)
    {
        using var http = new Transport((_, _) => Json(ChatReply));
        await Assert.ThrowsAsync<ArgumentException>(async () =>
        {
            using var chat = Manager(http, new() { [$"ai:providers:local:retry:{key}"] = value }).Chat();
            await chat.GetResponseAsync([new(ChatRole.User, "hi")]);
        });
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task Retry_after_is_honoured_and_a_wait_longer_than_max_delay_fails_over_immediately()
    {
        using var http = new Transport((n, sent) => sent.Uri.Host == "backup.test" ? Json(ChatReply)
            : n == 1 ? Status(429, retryAfterMs: "1") : n == 2 ? Status(429, retryAfter: "0") : Json(ChatReply));
        using var chat = Manager(http).Chat();
        Assert.Equal("Hello", (await chat.GetResponseAsync([new(ChatRole.User, "hi")])).Text);
        Assert.Equal(3, http.Requests.Count);

        using var slow = new Transport((_, sent) => sent.Uri.Host == "backup.test" ? Json(ChatReply) : Status(429, retryAfter: "3600"));
        var started = DateTime.UtcNow;
        using var failover = Manager(slow).Chat(new(Failover: [new("backup")]));
        Assert.Equal("Hello", (await failover.GetResponseAsync([new(ChatRole.User, "hi")])).Text);
        Assert.Equal(["local.test", "backup.test"], slow.Requests.Select(r => r.Uri.Host));
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Backoff_waits_between_attempts_and_respects_cancellation()
    {
        using var http = new Transport((n, _) => n == 1 ? Status(503) : Json(ChatReply));
        using var chat = Manager(http, new() { ["ai:providers:local:retry:delay"] = "0.2" }).Chat();
        var started = DateTime.UtcNow;
        await chat.GetResponseAsync([new(ChatRole.User, "hi")]);
        Assert.True(DateTime.UtcNow - started >= TimeSpan.FromMilliseconds(90), "expected at least half the base delay (jitter)");

        using var failing = new Transport((_, _) => Status(503));
        using var waiting = Manager(failing, new() { ["ai:providers:local:retry:delay"] = "30" }).Chat();
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.GetResponseAsync([new(ChatRole.User, "hi")], cancellationToken: cancel.Token));
        Assert.Single(failing.Requests);
    }

    [Fact]
    public async Task Connection_failures_are_retried()
    {
        using var http = new Transport((n, _) => n == 1 ? throw new HttpRequestException("connection refused") : Json(ChatReply));
        using var chat = Manager(http).Chat();
        Assert.Equal("Hello", (await chat.GetResponseAsync([new(ChatRole.User, "hi")])).Text);
        Assert.Equal(2, http.Requests.Count);
    }

    [Fact]
    public async Task Streams_are_retried_only_before_they_start()
    {
        const string events = "data: {\"id\":\"c\",\"object\":\"chat.completion.chunk\",\"created\":1,\"model\":\"m\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"Hi\"},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n";
        using var http = new Transport((n, _) => n == 1 ? Status(429) : new(HttpStatusCode.OK)
        {
            Content = new StringContent(events, Encoding.UTF8, "text/event-stream"),
        });
        using var chat = Manager(http).Chat();
        Assert.Equal("Hi", (await chat.GetStreamingResponseAsync([new(ChatRole.User, "hi")]).ToChatResponseAsync()).Text);
        Assert.Equal(2, http.Requests.Count);
    }

    [Fact]
    public async Task Requests_that_create_remote_state_are_retried_only_after_429()
    {
        var stored = new ChatOptions { AdditionalProperties = new() { [OpenAiGateway.StoreResponses] = true } };
        using var unavailable = new Transport((_, _) => Status(503));
        using var chat = Manager(unavailable).Chat(new("responses"));
        await Assert.ThrowsAsync<HttpRequestException>(() => chat.GetResponseAsync([new(ChatRole.User, "hi")], stored));
        await Assert.ThrowsAsync<HttpRequestException>(() => chat.GetResponseAsync([new(ChatRole.User, "hi")], new() { AllowBackgroundResponses = true }));
        Assert.Equal(2, unavailable.Requests.Count);

        using var limited = new Transport((n, _) => n == 1 ? Status(429) : Json(ResponsesReply));
        using var retried = Manager(limited).Chat(new("responses"));
        Assert.Equal("Hello", (await retried.GetResponseAsync([new(ChatRole.User, "hi")], stored)).Text);
        Assert.Equal(2, limited.Requests.Count);

        // A plain (store: false) Responses request has no remote state and is retried after 503 as well.
        using var plain = new Transport((n, _) => n == 1 ? Status(503) : Json(ResponsesReply));
        using var plainChat = Manager(plain).Chat(new("responses"));
        Assert.Equal("Hello", (await plainChat.GetResponseAsync([new(ChatRole.User, "hi")])).Text);
        Assert.Equal(2, plain.Requests.Count);
    }

    [Fact]
    public async Task Generation_is_retried_and_uploads_only_after_429()
    {
        using var http = new Transport((n, _) => n == 1 ? Status(503) : Json("""{"data":[{"index":0,"embedding":[0.1,0.2]}]}"""));
        var embeddings = await Manager(http).Generate(new GenerateEmbeddings(["hello"]));
        Assert.Equal(2, embeddings.Value[0].Length);
        Assert.Equal(2, http.Requests.Count);

        using var unavailable = new Transport((_, _) => Status(503));
        await Assert.ThrowsAsync<HttpRequestException>(() => Manager(unavailable).Generate(new UploadAiFile([1, 2, 3], "a.txt"), new("responses")));
        Assert.Single(unavailable.Requests);

        using var limited = new Transport((n, _) => n == 1 ? Status(429)
            : Json("""{"id":"file-1","object":"file","bytes":3,"filename":"a.txt","purpose":"assistants"}"""));
        var file = await Manager(limited).Generate(new UploadAiFile([1, 2, 3], "a.txt"), new("responses"));
        Assert.Equal("file-1", file.Value.Id);
        Assert.Equal(2, limited.Requests.Count);
        // Multipart boundaries differ per attempt; the rebuilt request carries the same file.
        Assert.All(limited.Requests, r => Assert.Contains("a.txt", r.Body));
    }

    [Fact]
    public async Task Google_RetryInfo_in_the_error_body_sets_the_wait_and_a_long_one_fails_fast_with_the_message()
    {
        static HttpResponseMessage Quota(string delay) => new(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent($$$"""{"error":{"code":429,"message":"Quota exceeded for metric: requests per day.","details":[{"@type":"type.googleapis.com/google.rpc.RetryInfo","retryDelay":"{{{delay}}}"}]}}""",
                Encoding.UTF8, "application/json"),
        };
        using var shortWait = new Transport((n, _) => n == 1 ? Quota("0.01s") : Json(ChatReply));
        using var chat = Manager(shortWait, new() { ["ai:providers:local:retry:delay"] = "30" }).Chat();
        Assert.Equal("Hello", (await chat.GetResponseAsync([new(ChatRole.User, "hi")])).Text);
        Assert.Equal(2, shortWait.Requests.Count);

        using var daily = new Transport((_, sent) => sent.Uri.Host == "backup.test" ? Json(ChatReply) : Quota("9219s"));
        using var alone = Manager(daily).Chat();
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => alone.GetResponseAsync([new(ChatRole.User, "hi")]));
        Assert.Contains("Quota exceeded", error.Message);
        Assert.Single(daily.Requests);
        using var failover = Manager(daily).Chat(new(Failover: [new("backup")]));
        Assert.Equal("Hello", (await failover.GetResponseAsync([new(ChatRole.User, "hi")])).Text);
    }
}
