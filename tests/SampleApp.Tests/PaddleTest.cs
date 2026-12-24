using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using DotBlaze;
using DotBlaze.Cashier;
using Xunit;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class PaddleTest(BlogApp app) : IClassFixture<BlogApp>
{
    const string Secret = "pdl_ntfset_local";
    static PaddleGateway Gateway => new("pdl_sdbx_apikey_local", Secret);
    static Func<string, string, Task<bool>> Linked => (_, _) => Task.FromResult(true);

    static object Subscription(string customer, string status) => new
    {
        data = new { id = "sub_1", customer_id = customer, status, items = new object[] { new { price = new { id = "pri_a" }, quantity = 2 }, new { price = new { id = "pri_b" }, quantity = 1 } } },
    };

    static object Transaction(string customer, string status = "completed") => new
    {
        id = "txn_1", customer_id = customer, subscription_id = "sub_1", status,
        details = new { totals = new { grand_total = "1500" }, line_items = new[] { new { id = "txnitm_1", totals = new { total = "1500" } } } },
    };

    static HttpFake Fake(string customer, string status = "active", Dictionary<string, FakeResponse>? more = null)
    {
        var stubs = new Dictionary<string, FakeResponse>(more ?? [])
        {
            ["sandbox-api.paddle.com/subscriptions/sub_1*"] = Http.Response(Subscription(customer, status)),
            ["sandbox-api.paddle.com/transactions?*"] = Http.Response(new { data = new[] { Transaction(customer) } }),
        };
        return Http.Fake(stubs).PreventStrayRequests();
    }

    static (byte[] Body, string Signature) Event(string id, string customer, string type = "subscription.updated", long age = 0, string secret = Secret)
    {
        var body = JsonSerializer(new { event_id = id, event_type = type, data = new { id = type.StartsWith("sub") ? "sub_1" : "txn_1", subscription_id = "sub_1", customer_id = customer, status = "canceled" } });
        var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - age;
        var hash = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{ts}:{Encoding.UTF8.GetString(body)}")));
        return (body, $"ts={ts};h1={new string('0', 64)};h1={hash}");
        static byte[] JsonSerializer(object value) => System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(value);
    }

    [Fact]
    public Task Webhooks_are_verified_applied_once_and_read_the_current_state() => app.Run(async () =>
    {
        const string customer = "ctm_hook";
        Fake(customer);
        var (body, signature) = Event("evt_1", customer);   // says canceled, but Paddle now says active
        Assert.True(await Gateway.Receive(body, signature, Linked));
        Assert.True(await Gateway.Active(customer, "sub_1"));
        Assert.False(await Gateway.Receive(body, signature, Linked));

        Fake(customer, "past_due");
        (body, signature) = Event("evt_2", customer, "transaction.payment_failed");
        Assert.True(await Gateway.Receive(body, signature, Linked));
        Assert.False(await Gateway.Active(customer));

        (body, signature) = Event("evt_3", customer);
        await Assert.ThrowsAsync<AuthorizationException>(() => Gateway.Receive(body, signature, (_, _) => Task.FromResult(false)));
        body[^3] ^= 1;
        await Assert.ThrowsAsync<AuthorizationException>(() => Gateway.Receive(body, signature, Linked));
        foreach (var bad in new[] { Event("evt_4", customer, age: 600), Event("evt_4", customer, secret: "other") })
            await Assert.ThrowsAsync<AuthorizationException>(() => Gateway.Receive(bad.Body, bad.Signature, Linked));
        foreach (var junk in new[] { "", "ts=1", "h1=00", null! })
            await Assert.ThrowsAsync<AuthorizationException>(() => Gateway.Receive(body, junk, Linked));
        (body, signature) = Event("evt_5", customer, "address.created");
        Assert.False(await Gateway.Receive(body, signature, Linked));
    });

    [Fact]
    public Task Subscriptions_of_other_customers_are_refused() => app.Run(async () =>
    {
        var http = Fake("ctm_other");
        await Assert.ThrowsAsync<AuthorizationException>(() => Gateway.CancelAtPeriodEnd("ctm_mine", "sub_1"));
        await Assert.ThrowsAsync<AuthorizationException>(() => Gateway.Reconcile("ctm_mine", "sub_1"));
        await Assert.ThrowsAsync<ArgumentException>(() => Gateway.CancelNow("ctm_mine", "sub_1/../x"));
        http.AssertNotSent(r => r.Method != "GET");
    });

    [Fact]
    public Task Changing_a_price_keeps_the_other_items() => app.Run(async () =>
    {
        var http = Fake("ctm_1");
        await Gateway.ChangePrice("ctm_1", "sub_1", "pri_a", "pri_c", prorate: true);
        Assert.Equal("""{"items":[{"price_id":"pri_c","quantity":2},{"price_id":"pri_b","quantity":1}],"proration_billing_mode":"prorated_immediately"}""", http.Sent[^1].Body);
        await Gateway.ChangeQuantity("ctm_1", "sub_1", "pri_b", 5, prorate: false);
        Assert.Equal("""{"items":[{"price_id":"pri_a","quantity":2},{"price_id":"pri_b","quantity":5}],"proration_billing_mode":"full_next_billing_period"}""", http.Sent[^1].Body);
        await Assert.ThrowsAsync<AuthorizationException>(() => Gateway.ChangePrice("ctm_1", "sub_1", "pri_x", "pri_c", true));
        await Gateway.PauseAtPeriodEnd("ctm_1", "sub_1");
        Assert.EndsWith("/subscriptions/sub_1/pause", http.Sent[^1].Url);
        await Gateway.KeepSubscription("ctm_1", "sub_1");
        Assert.Equal(("PATCH", """{"scheduled_change":null}"""), (http.Sent[^1].Method, http.Sent[^1].Body));
        var snapshot = await Gateway.Snapshot("ctm_1", "sub_1");
        Assert.Equal(("txn_1", 1500L, "paid"), (snapshot.Invoice, snapshot.Amount, snapshot.Status));
    });

    [Fact]
    public Task Customers_checkouts_portal_and_refunds() => app.Run(async () =>
    {
        var http = Fake("ctm_1", more: new()
        {
            ["sandbox-api.paddle.com/customers"] = Http.Sequence().Push(new { data = new { id = "ctm_1", email = "a@example.test" } }, 201).Push(new { error = new { code = "customer_already_exists" } }, 409),
            ["sandbox-api.paddle.com/customers?*"] = Http.Response(new { data = new[] { new { id = "ctm_1", email = "a@example.test" } } }),
            ["sandbox-api.paddle.com/customers/ctm_1/portal-sessions"] = Http.Response(new { data = new { urls = new { general = new { overview = "https://customer-portal.paddle.com/x" } } } }),
            ["sandbox-api.paddle.com/transactions"] = Http.Response(new { data = new { id = "txn_9", customer_id = "ctm_1", checkout = new { url = "https://example.test/pay?_ptxn=txn_9" } } }),
            ["sandbox-api.paddle.com/transactions/txn_1"] = Http.Response(new { data = Transaction("ctm_1") }),
            ["sandbox-api.paddle.com/transactions/txn_2"] = Http.Response(new { data = Transaction("ctm_2") }),
            ["sandbox-api.paddle.com/adjustments"] = Http.Response(new { data = new { id = "adj_1", transaction_id = "txn_1" } }),
        });
        Assert.Equal("ctm_1", await Gateway.Customer("a@example.test", "A"));
        Assert.Equal("ctm_1", await Gateway.Customer("a@example.test"));   // exists already
        Assert.Equal("Bearer pdl_sdbx_apikey_local", http.Sent[0].Headers["Authorization"]);
        var checkout = await Gateway.Checkout("ctm_1", "pri_a", 3, new { order = 7 });
        Assert.Equal(("txn_9", "https://example.test/pay?_ptxn=txn_9"), (checkout.Transaction, checkout.Url!.ToString()));
        Assert.Equal(7, JsonNode.Parse(http.Sent[^1].Body)!["custom_data"]!["order"]!.GetValue<int>());
        Assert.Equal("customer-portal.paddle.com", (await Gateway.Portal("ctm_1", "sub_1")).Host);

        Assert.Equal("adj_1", await Gateway.RefundPayment("ctm_1", "txn_1", "duplicate"));
        Assert.Equal("full", JsonNode.Parse(http.Sent[^1].Body)!["type"]!.ToString());
        await Gateway.RefundPayment("ctm_1", "txn_1", "partial", 500);
        Assert.Equal("""[{"item_id":"txnitm_1","type":"partial","amount":"500"}]""", JsonNode.Parse(http.Sent[^1].Body)!["items"]!.ToJsonString());
        var sent = http.Sent.Count(r => r.Url.EndsWith("/adjustments"));
        await Assert.ThrowsAsync<ArgumentException>(() => Gateway.RefundPayment("ctm_1", "txn_1", "too much", 1501));
        await Assert.ThrowsAsync<AuthorizationException>(() => Gateway.RefundPayment("ctm_1", "txn_2", "not theirs"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Gateway.RefundPayment("ctm_1", "txn_3", "unknown"));   // no fake for it
        Assert.Equal(sent, http.Sent.Count(r => r.Url.EndsWith("/adjustments")));
    });

    [Fact]
    public Task Live_needs_a_live_key_and_keeps_its_own_records() => app.Run(async () =>
    {
        Assert.Throws<ArgumentException>(() => new PaddleGateway("pdl_live_apikey_x", Secret));
        Assert.Throws<ArgumentException>(() => PaddleGateway.Live("pdl_sdbx_apikey_x", Secret));
        Assert.Throws<ArgumentException>(() => new PaddleGateway("pdl_sdbx_apikey_x", ""));
        Fake("ctm_mode");
        await Gateway.Reconcile("ctm_mode", "sub_1");
        Assert.True(await Gateway.Active("ctm_mode"));
        Assert.False(await PaddleGateway.Live("pdl_live_apikey_x", Secret).Active("ctm_mode"));
    });
}
