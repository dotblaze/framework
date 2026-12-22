using System.Net;
using Microsoft.Extensions.Configuration;

namespace DotBlaze.Tests;

[Collection("database")]
public class HttpPoolTest
{
    /// <summary>Holds requests until <paramref name="together"/> of them are in progress, and records the highest number seen.</summary>
    sealed class Server(int together) : HttpMessageHandler, IHttpClientFactory
    {
        readonly TaskCompletionSource full = new();
        int active;
        public int Peak;

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/refused") throw new HttpRequestException("refused");
            if (path == "/slow") await Task.Delay(Timeout.Infinite, token);
            lock (this) { Peak = Math.Max(Peak, ++active); if (active >= together) full.TrySetResult(); }
            await full.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            await Task.Delay(20, token);
            lock (this) active--;
            return new HttpResponseMessage(path == "/broken" ? HttpStatusCode.InternalServerError : HttpStatusCode.OK) { Content = new StringContent(path) };
        }
    }

    static async Task With(Server server, Func<Task> work)
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            Facade.Swap<IHttpClientFactory>(server);
            await work();
        });
    }

    [Fact]
    public async Task Sends_at_the_same_time_and_keeps_the_order()
    {
        var server = new Server(together: 3);   // answers only once all three have arrived
        await With(server, async () =>
        {
            var responses = await Http.Pool(pool => [pool.Get("https://a.test/1"), pool.As("two").WithToken("t").Post("https://a.test/2", new { x = 1 }), pool.Get("https://a.test/3")]);
            Assert.Equal(3, responses.Count);
            Assert.Equal(["/1", "/2", "/3"], new[] { responses[0], responses[1], responses[2] }.Select(r => r.Body));
            Assert.Equal("/2", responses["two"].Body);
            Assert.True(responses.Successful());
            Assert.Throws<KeyNotFoundException>(() => responses["three"]);
        });
    }

    [Fact]
    public async Task Concurrency_limits_the_requests_in_progress()
    {
        var server = new Server(together: 2);
        await With(server, async () =>
        {
            var responses = await Http.Pool(pool => Enumerable.Range(0, 8).Select(i => pool.Get($"https://a.test/{i}")), concurrency: 2);
            Assert.Equal(8, responses.Count);
        });
        Assert.Equal(2, server.Peak);
    }

    [Fact]
    public async Task A_failed_request_does_not_affect_the_others()
    {
        await With(new Server(together: 1), async () =>
        {
            var responses = await Http.Pool(pool =>
            [
                pool.As("refused").Get("https://a.test/refused"),
                pool.As("slow").Timeout(1).Get("https://a.test/slow"),
                pool.As("broken").Get("https://a.test/broken"),
                pool.As("ok").Get("https://a.test/ok"),
            ]);
            Assert.True(responses["ok"].Ok());
            Assert.True(responses["broken"].ServerError());
            Assert.Null(responses.Exception("broken"));
            Assert.IsType<HttpRequestException>(responses.Exception("refused"));
            Assert.IsAssignableFrom<OperationCanceledException>(responses.Exception(1));
            Assert.Throws<HttpRequestException>(() => responses["refused"]);
            Assert.False(responses.Successful());
        });
    }

    [Fact]
    public async Task Works_with_the_fake_and_rejects_mistakes()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            Http.Fake(new() { ["a.test/users"] = Http.Response(new { name = "Ali" }) });
            var responses = await Http.Pool(pool => [pool.As("users").Get("https://a.test/users")]);
            Assert.Equal("Ali", (string?)responses["users"].Json()?["name"]);
            Assert.Equal(0, (await Http.Pool(_ => [])).Count);
            Http.AssertSentCount(1);

            await Assert.ThrowsAsync<ArgumentException>(() => Http.Pool(pool => [pool.As("x").Get("https://a.test"), pool.As("x").Get("https://a.test")]));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Http.Pool(pool => { _ = pool.Get("https://a.test"); return []; }));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Http.Pool(pool => [pool.Get("https://a.test")], concurrency: 0));
            Http.AssertSentCount(1);   // nothing was sent by a rejected pool
            // An invalid request is a bug, not a connection error.
            await Assert.ThrowsAsync<InvalidOperationException>(() => Http.Pool(pool => [pool.Get("/relative")]));
        });
    }
}
