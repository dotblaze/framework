# Webhook outbox and retries

Deliver an event to a named destination with retry history. Exercise timeout, HTTP error, redirect, success and operator replay offline.

[DotBlaze.Webhook](../src/DotBlaze.Webhook) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [API reference](#api)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

Target .NET 10 and use the same DotBlaze 1.5.x version for all first-party packages. In an application that does not yet reference this package, run the following from its project directory.

```shell
dotnet add package DotBlaze.Webhook
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Webhook/DotBlaze.Webhook.csproj
```

Apply the webhook migrations. Supply a server-controlled dictionary of HTTPS destinations and a managed HTTP client with automatic redirects disabled. The fake handler below intercepts every request.

For a new host, review the [migration setup](migrations.md) and run `dotblaze migrate` (SDK fallback `dotnet run -- migrate`) against a development database. The test host prepares its own schema.

<a name="usage"></a>

## Integration steps

1. Enqueue a named destination and a serialized payload with the business change. Keep credentials out of the payload. Workers should use the same destination registry.
2. Call `Drain` from scheduled work. The example sets retry time to zero only in its disposable database to avoid sleeping between simulated failures.
3. Inspect `Recent` and `History` before an explicit replay. Let the receiver deduplicate using the idempotency header. Restrict replay to an authorized operator.

Each attempt reserves the delivery for 60 seconds. Keep custom HTTP timeouts below this interval. If a worker stops mid-delivery, the next `Drain` after expiry preserves a recorded outcome or marks the attempt `unknown`. Attempts one through four remain eligible for automatic retry. From the fifth attempt onward, recovery alone does not send another request or increase the count returned by `Drain`.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/WebhookGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Webhook;
using System.Net;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class WebhookGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    sealed class DeliveryFixture : HttpMessageHandler
    {
        int calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.True(request.Headers.Contains("Idempotency-Key"));
            Assert.Equal("https://example.test/", request.RequestUri!.AbsoluteUri);
            return ++calls switch
            {
                1 => throw new TaskCanceledException("Delivery timed out"),
                2 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)),
                3 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)
                    { Headers = { Location = new Uri("https://unapproved.example/") } }),
                _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))
            };
        }
    }

    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        using var http = new HttpClient(new DeliveryFixture());
        var outbox = new Outbox(new Dictionary<string, Uri> { ["ops"] = new("https://example.test") }, http);
        var id = await outbox.Enqueue("ops", "{}");
        Assert.Empty(await outbox.History(id));
        foreach (var expected in new[] { "unavailable", "500", "302" })
        {
            Assert.Equal(1, await outbox.Drain());
            var failure = Assert.Single(await outbox.Recent("ops", failuresOnly: true));
            Assert.Empty(failure.Payload);
            Assert.Equal(expected, failure.Result);
            Assert.Equal(0, await outbox.Drain());
            await DB.Table("webhook_outbox").Where("id", id).Update(new { retry_at = 0L });
        }
        await Assert.ThrowsAsync<AuthorizationException>(() => outbox.Recent("unknown"));
        await outbox.Drain();
        await outbox.Send(id);
        Assert.Equal(["sent", "302", "500", "unavailable"], (await outbox.History(id)).Select(a => a.Result));
        await outbox.Send(id, replay: true);
        Assert.Equal(["sent", "sent", "302", "500", "unavailable"], (await outbox.History(id)).Select(a => a.Result));
        await Assert.ThrowsAsync<AuthorizationException>(() => outbox.Enqueue("unknown", "{}"));
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~WebhookGuideTest
```

Each failed attempt delays the next delivery. A redirect is recorded rather than followed. A second normal send after success adds no attempt. Explicit replay creates one additional success.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Webhook`. The linked declarations include implementation details and any additional members.

<a name="api-verified-t"></a>

### [`Verified<T>`](../src/DotBlaze.Webhook/Webhook.cs)

```text
Verified<T>(string Id, T Event)
```

<a name="api-inbox-t"></a>

### [`Inbox<T>`](../src/DotBlaze.Webhook/Webhook.cs)

```text
Inbox<T>(string source, Func<byte[], string, Verified<T>?> verify)
Task<bool> Receive(byte[] raw, string signature, Func<T, Task> apply)
```

<a name="api-outbox"></a>

### [`Outbox`](../src/DotBlaze.Webhook/Webhook.cs)

```text
Outbox(IReadOnlyDictionary<string, Uri> destinations, HttpClient? transport = null)
Task<List<Delivery>> Recent(string destination, int limit = 25, bool failuresOnly = false)
Task<int> Drain(int limit = 50)
Task<List<Attempt>> History(long id)
Task<long> Enqueue(string destination, string payload)
Task Send(long id, bool replay = false)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Drain returns zero.** Check whether retry time has arrived and whether the event is already delivered.
- **Unknown delivery outcome.** Check `Recent(destination, failuresOnly: true)` and the receiver's records for the idempotency key. The receiver may already have processed the event. Use `Send(id, replay: true)` only after review.
- **Unknown destination.** Register the symbolic name in the worker and request host. Never accept an arbitrary destination URL from form data.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/ReleaseTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~ReleaseTest.Webhook_records
```

[Event triggers and retryable actions](automation.md) · [Queues](queues.md)
