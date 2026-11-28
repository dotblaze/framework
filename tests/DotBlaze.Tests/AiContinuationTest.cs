using System.Net;
using System.Text;
using System.Text.Json;
using DotBlaze.ArtificialIntelligence;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

public partial class AiContinuationTest
{
    sealed record Sent(string Method, Uri Uri, string Body);
    sealed class Transport(Func<Sent, HttpResponseMessage> reply) : HttpMessageHandler, IHttpClientFactory
    {
        public List<Sent> Requests { get; } = [];
        public HttpClient CreateClient(string name) => new(this, false);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sent = new Sent(request.Method.Method, request.RequestUri!, request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
            Requests.Add(sent);
            return reply(sent);
        }
    }

    static IConfiguration Config(string key = "test-key", string url = "https://openai.test/v1/", string tenant = "tenant-1") =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ai:default"] = "primary",
            ["ai:providers:primary:driver"] = "openai",
            ["ai:providers:primary:key"] = key,
            ["ai:providers:primary:url"] = url,
            ["ai:providers:primary:headers:OpenAI-Project"] = tenant,
            ["ai:providers:primary:retry:delay"] = "0",
            ["ai:providers:backup:driver"] = "openai",
            ["ai:providers:backup:key"] = "backup-key",
            ["ai:providers:backup:url"] = "https://backup.test/v1/",
        }).Build();
    static IChatClient Client(Transport http, IConfiguration? config = null, string provider = "primary") =>
        new OpenAiGateway(http).CreateChatClient(provider, (config ?? Config()).GetSection("ai:providers:primary"));
    static HttpResponseMessage Json(string value) => new(HttpStatusCode.OK) { Content = new StringContent(value, Encoding.UTF8, "application/json") };
    const string Completed = """{"id":"resp_test","model":"gpt-test","status":"completed","output":[{"id":"msg_1","type":"message","role":"assistant","content":[{"type":"output_text","text":"Done"}]}]}""";
    static string Pending(string status = "queued", string id = "resp_test") => JsonSerializer.Serialize(new
    {
        id, model = "gpt-test", status,
        output = new[] { new { id = "fc_1", type = "function_call", status = "in_progress", arguments = "{", name = "danger", call_id = "call_1" } },
    });
    static async Task<ResponseContinuationToken> Token(Transport http)
    {
        using var client = Client(http);
        return (await client.GetResponseAsync([new(ChatRole.User, "start")], new() { AllowBackgroundResponses = true })).ContinuationToken!;
    }

    [Fact]
    public async Task Default_is_stateless_and_storage_is_explicit()
    {
        using var http = new Transport(_ => Json(Completed));
        using var client = Client(http);
        var normal = await client.GetResponseAsync([new(ChatRole.User, "hi")]);
        Assert.Null(normal.ConversationId);
        Assert.False(JsonDocument.Parse(http.Requests[0].Body).RootElement.GetProperty("store").GetBoolean());
        var stored = await client.GetResponseAsync([new(ChatRole.User, "hi")], new() { AdditionalProperties = new() { [OpenAiGateway.StoreResponses] = true } });
        Assert.Equal("resp_test", stored.ConversationId);
        Assert.True(JsonDocument.Parse(http.Requests[1].Body).RootElement.GetProperty("store").GetBoolean());
    }

    [Theory]
    [InlineData("resp_previous", "previous_response_id", "resp_test")]
    [InlineData("conv_existing", "conversation", "conv_existing")]
    public async Task Remote_history_sends_only_the_new_input(string id, string field, string next)
    {
        using var http = new Transport(_ => Json(Completed));
        using var client = Client(http);
        var response = await client.GetResponseAsync([new(ChatRole.User, "next")], new() { ConversationId = id });
        var body = JsonDocument.Parse(Assert.Single(http.Requests).Body).RootElement;
        Assert.Equal(id, body.GetProperty(field).GetString());
        Assert.True(body.GetProperty("store").GetBoolean());
        Assert.Equal(1, body.GetProperty("input").GetArrayLength());
        Assert.Equal(next, response.ConversationId);
    }

    [Fact]
    public async Task Background_poll_roundtrip_withholds_partial_calls_and_preserves_token_bytes()
    {
        var index = 0;
        using var http = new Transport(_ => Json(index++ switch { 0 => Pending(), 1 => Pending("in_progress"), _ => Completed }));
        using var client = Client(http);
        var pending = await client.GetResponseAsync([new(ChatRole.User, "start")], new() { AllowBackgroundResponses = true });
        Assert.Empty(pending.Messages);
        Assert.Null(pending.FinishReason);
        Assert.Null(pending.ConversationId);
        var body = JsonDocument.Parse(http.Requests[0].Body).RootElement;
        Assert.True(body.GetProperty("background").GetBoolean());
        Assert.True(body.GetProperty("store").GetBoolean());
        var restored = ResponseContinuationToken.FromBytes(pending.ContinuationToken!.ToBytes());
        using var recreated = Client(http);
        pending = await recreated.GetResponseAsync([], new() { ContinuationToken = restored });
        Assert.Empty(pending.Messages);
        Assert.NotNull(pending.ContinuationToken);
        var done = await recreated.GetResponseAsync([], new() { ContinuationToken = pending.ContinuationToken });
        Assert.Equal("Done", done.Text);
        Assert.Equal("resp_test", done.ConversationId);
        Assert.Null(done.ContinuationToken);
        Assert.All(http.Requests.Skip(1), request =>
        {
            Assert.Equal("GET", request.Method);
            Assert.Equal("/v1/responses/resp_test", request.Uri.AbsolutePath);
            Assert.Empty(request.Uri.Query);
            Assert.Empty(request.Body);
        });
    }

    [Theory]
    [InlineData("key")]
    [InlineData("endpoint")]
    [InlineData("tenant")]
    [InlineData("provider")]
    [InlineData("tamper")]
    [InlineData("oversize")]
    [InlineData("foreign")]
    public async Task Invalid_and_cross_account_tokens_fail_before_http(string kind)
    {
        using var http = new Transport(_ => Json(Pending()));
        var token = await Token(http);
        var config = kind switch
        {
            "key" => Config(key: "other-key"), "endpoint" => Config(url: "https://other.test/v1/"),
            "tenant" => Config(tenant: "other-project"), _ => Config(),
        };
        if (kind == "tamper") { var bytes = token.ToBytes().ToArray(); bytes[30] ^= 1; token = ResponseContinuationToken.FromBytes(bytes); }
        if (kind == "oversize") token = ResponseContinuationToken.FromBytes(new byte[513]);
        if (kind == "foreign") token = ResponseContinuationToken.FromBytes(Encoding.UTF8.GetBytes("https://evil.test/path"));
        using var client = Client(http, config, kind == "provider" ? "other" : "primary");
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetResponseAsync([], new() { ContinuationToken = token }));
        Assert.Single(http.Requests);
    }

    [Theory]
    [InlineData("resp_../escape")]
    [InlineData("https://evil.test/path")]
    [InlineData("resp_x?query=1")]
    [InlineData("resp_")]
    [InlineData(" ")]
    public async Task Invalid_history_ids_fail_before_http(string id)
    {
        using var http = new Transport(_ => Json(Completed));
        using var client = Client(http);
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetResponseAsync([], new() { ConversationId = id }));
        Assert.Empty(http.Requests);
    }

    [Theory]
    [InlineData("messages")]
    [InlineData("history")]
    [InlineData("instructions")]
    [InlineData("temperature")]
    [InlineData("store")]
    public async Task Poll_rejects_new_work_and_storage_conflicts(string kind)
    {
        using var http = new Transport(_ => Json(Pending()));
        var options = new ChatOptions { ContinuationToken = await Token(http) };
        if (kind == "history") options.ConversationId = "resp_previous";
        if (kind == "instructions") options.Instructions = "new instructions";
        if (kind == "temperature") options.Temperature = .5f;
        if (kind == "store") options.AdditionalProperties = new() { [OpenAiGateway.StoreResponses] = false };
        using var client = Client(http);
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetResponseAsync(kind == "messages" ? [new(ChatRole.User, "new")] : [], options));
        Assert.Single(http.Requests);
    }

    [Fact]
    public async Task Poll_tokens_cannot_be_used_to_resume_streams()
    {
        using var http = new Transport(_ => Json(Pending()));
        var options = new ChatOptions { ContinuationToken = await Token(http) };
        using var client = Client(http);
        await Assert.ThrowsAsync<ArgumentException>(async () =>
        {
            await foreach (var _ in client.GetStreamingResponseAsync([], options)) { }
        });
        Assert.Single(http.Requests);
    }

    [Theory]
    [InlineData("failed")]
    [InlineData("cancelled")]
    [InlineData("incomplete")]
    [InlineData("unknown")]
    public async Task Terminal_failure_never_releases_partial_calls(string status)
    {
        using var http = new Transport(_ => Json(Pending(status)));
        using var client = Client(http);
        await Assert.ThrowsAsync<InvalidDataException>(() => client.GetResponseAsync([], new() { AllowBackgroundResponses = true }));
    }

    [Fact]
    public async Task Poll_checks_response_id_and_caller_cancellation()
    {
        var index = 0;
        using var http = new Transport(_ => Json(index++ == 0 ? Pending() : Pending(id: "resp_other")));
        var token = await Token(http);
        using var client = Client(http);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetResponseAsync([], new() { ContinuationToken = token }, cancel.Token));
        Assert.Single(http.Requests);
        await Assert.ThrowsAsync<InvalidDataException>(() => client.GetResponseAsync([], new() { ContinuationToken = token }));
    }

    [Theory]
    [InlineData("background", false)]
    [InlineData("history", false)]
    [InlineData("history", true)]
    [InlineData("store", false)]
    [InlineData("store", true)]
    [InlineData("poll", false)]
    public async Task Remote_operations_never_fail_over(string kind, bool stream)
    {
        using var http = new Transport(_ => new(HttpStatusCode.ServiceUnavailable));
        using var services = new ServiceCollection().BuildServiceProvider();
        using var client = new AiManager(Config(), http, services).Chat(new(Failover: [new("backup")]));
        var options = new ChatOptions();
        if (kind == "background") options.AllowBackgroundResponses = true;
        if (kind == "history") options.ConversationId = "resp_previous";
        if (kind == "store") options.AdditionalProperties = new() { [OpenAiGateway.StoreResponses] = true };
        if (kind == "poll")
        {
            using var creator = new Transport(_ => Json(Pending()));
            options.ContinuationToken = await Token(creator);
        }
        if (stream)
            await Assert.ThrowsAsync<HttpRequestException>(async () => { await foreach (var _ in client.GetStreamingResponseAsync([], options)) { } });
        else await Assert.ThrowsAsync<HttpRequestException>(() => client.GetResponseAsync([], options));
        // Creating remote state is retried only after 429; polling is a read and is retried on the same provider.
        Assert.Equal(kind == "poll" ? 3 : 1, http.Requests.Count);
        Assert.All(http.Requests, r => Assert.Equal("openai.test", r.Uri.Host));
    }
}
