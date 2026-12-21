using System.Net;
using System.Net.Http.Json;
using System.Text;
using DotBlaze;
using DotBlaze.Cashier;
using DotBlaze.MediaLibrary;
using DotBlaze.OpenApi;
using DotBlaze.Scout;
using DotBlaze.Backup;
using DotBlaze.Webhook;
using Microsoft.Data.Sqlite;

namespace SampleApp.Tests;

[Collection("app")]
public class ReleaseTest(BlogApp app) : IClassFixture<BlogApp>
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

    sealed class StripeFixture(bool live = false, bool? invoiceLive = null, string checkoutCustomer = "cus_demo") : HttpMessageHandler
    {
        public int Requests { get; private set; }
        public string SubscriptionStatus { get; set; } = "active";
        public string Customer { get; init; } = "cus_demo";
        public Func<Task>? BeforeResponse { get; set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal("api.stripe.com", request.RequestUri?.Host);
            if (request.RequestUri!.AbsolutePath == "/v1/payment_intents/pi_demo")
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { id = "pi_demo", @object = "payment_intent",
                    customer = "cus_demo", livemode = live, amount_received = 123, status = "succeeded" }) };
            if (request.Method == HttpMethod.Post)
            {
                var payload = await request.Content!.ReadAsStringAsync(token);
                Assert.True(request.Headers.Contains("Idempotency-Key"));
                if (request.RequestUri!.AbsolutePath == "/v1/checkout/sessions")
                {
                    Assert.Contains("price_test", payload);
                    Assert.Contains("mode=subscription", payload);
                    return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { id = "cs_test", @object = "checkout.session", mode = "subscription", customer = checkoutCustomer, livemode = live }) };
                }
                if (request.RequestUri.AbsolutePath == "/v1/refunds")
                {
                    Assert.Contains("payment_intent=pi_demo", payload);
                    Assert.Contains("amount=50", payload);
                    return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { id = "re_demo", @object = "refund", payment_intent = "pi_demo", amount = 50 }) };
                }
                if (payload.Contains("price_new"))
                {
                    Assert.Contains("proration_behavior=create_prorations", payload);
                    Assert.Contains("si_demo", payload);
                }
                else Assert.Contains("cancel_at_period_end=true", payload);
            }
            Assert.Equal("/v1/subscriptions/sub_test", request.RequestUri!.AbsolutePath);
            var status = SubscriptionStatus;
            if (BeforeResponse != null) await BeforeResponse();
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { id = "sub_test", @object = "subscription",
                status, customer = Customer, livemode = live, items = new { data = new[] { new { id = "si_demo", quantity = 2 } } },
                latest_invoice = new { id = "in_demo", @object = "invoice", customer = Customer, livemode = invoiceLive ?? live, status = "paid", amount_paid = 123 } }) };
        }
    }

    static Stripe.IHttpClient Transport(StripeFixture fixture) => new Stripe.SystemNetHttpClient(new HttpClient(fixture), 0);

    [Fact]
    public async Task Stripe_live_requires_explicit_matching_credentials_and_valid_operation_keys()
    {
        var fixture = new StripeFixture(true);
        var transport = Transport(fixture);
        Assert.Throws<ArgumentException>(() => new StripeGateway("rk_live_local", "whsec_local", transport));
        Assert.Throws<ArgumentException>(() => StripeGateway.Live("sk_test_local", "whsec_local", transport));
        Assert.Throws<ArgumentException>(() => StripeGateway.Live("sk_live_", "whsec_local", transport));
        Assert.Throws<ArgumentException>(() => StripeGateway.Live("sk_live_local", "whsec_", transport));
        var gateway = StripeGateway.Live("rk_live_local", "whsec_local", transport);
        Assert.True(gateway.IsLive);
        await Assert.ThrowsAsync<ArgumentException>(() => gateway.CancelAtPeriodEnd("cus_demo", "sub_test", new string('k', 256)));
        await Assert.ThrowsAsync<ArgumentException>(() => gateway.RefundPayment("cus_demo", "pi_demo", 50, "invalid\nkey"));
        await Assert.ThrowsAsync<ArgumentException>(() => gateway.Snapshot("cus_demo", "sub_test/other"));
        Assert.Equal(0, fixture.Requests);
        var session = await gateway.Checkout("cus_demo", "price_test", 1, new("https://example.test/done"),
            new("https://example.test/back"), "checkout");
        Assert.True(session.Livemode);
        Assert.Equal(50, (await gateway.RefundPayment("cus_demo", "pi_demo", 50, "refund")).Amount);
        await gateway.ChangePrice("cus_demo", "sub_test", "si_demo", "price_new", true, "change");
        await gateway.CancelAtPeriodEnd("cus_demo", "sub_test", "cancel");
        Assert.Equal(7, fixture.Requests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stripe_rejects_opposite_mode_before_mutating(bool live)
    {
        var fixture = new StripeFixture(!live);
        var gateway = live ? StripeGateway.Live("sk_live_local", "whsec_local", Transport(fixture))
            : new StripeGateway("sk_test_local", "whsec_local", Transport(fixture));
        await Assert.ThrowsAsync<AuthorizationException>(() => gateway.RefundPayment("cus_demo", "pi_demo", 50, "refund"));
        await Assert.ThrowsAsync<AuthorizationException>(() => gateway.CancelAtPeriodEnd("cus_demo", "sub_test", "cancel"));
        Assert.Equal(2, fixture.Requests);
    }

    static (byte[] Bytes, string Signature) SignedSubscription(bool live, bool objectLive, string customer = "cus_demo", string eventId = "evt_isolation")
    {
        var epoch = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var json = System.Text.Json.JsonSerializer.Serialize(new
        {
            id = eventId, @object = "event", type = "customer.subscription.updated",
            api_version = Stripe.StripeConfiguration.ApiVersion, livemode = live,
            data = new { @object = new { id = "sub_test", @object = "subscription", customer, livemode = objectLive } }
        });
        var mac = System.Security.Cryptography.HMACSHA256.HashData(Encoding.UTF8.GetBytes("whsec_local"), Encoding.UTF8.GetBytes($"{epoch}.{json}"));
        return (Encoding.UTF8.GetBytes(json), $"t={epoch},v1={Convert.ToHexStringLower(mac)}");
    }

    [Fact]
    public Task Stripe_isolates_entitlements_and_signed_event_receipts_by_mode() => app.Run(async () =>
    {
        var fixture = new StripeFixture(true);
        var live = StripeGateway.Live("sk_live_local", "whsec_local", Transport(fixture));
        var test = new StripeGateway("sk_test_local", "whsec_local", Transport(new()));
        var sandbox = SignedSubscription(false, false);
        var production = SignedSubscription(true, true);
        var mixed = SignedSubscription(true, false);
        Task<bool> Linked(string c, string s) => Task.FromResult(c == "cus_demo" && s == "sub_test");
        Assert.True(await test.Receive(sandbox.Bytes, sandbox.Signature, Linked));
        Assert.True(await test.Active("cus_demo", "sub_test"));
        Assert.False(await live.Active("cus_demo"));
        await Assert.ThrowsAsync<AuthorizationException>(() => live.Receive(sandbox.Bytes, sandbox.Signature, Linked));
        await Assert.ThrowsAsync<AuthorizationException>(() => live.Receive(mixed.Bytes, mixed.Signature, Linked));
        await Assert.ThrowsAsync<AuthorizationException>(() => test.Receive(production.Bytes, production.Signature, Linked));
        await Assert.ThrowsAsync<AuthorizationException>(() => live.Receive(production.Bytes, production.Signature, (_, _) => Task.FromResult(false)));
        Assert.Equal(0, fixture.Requests);
        Assert.True(await live.Receive(production.Bytes, production.Signature, Linked));
        Assert.True(await live.Active("cus_demo", "sub_test"));
        Assert.False(await live.Receive(production.Bytes, production.Signature, Linked));
        Assert.Equal(1, fixture.Requests);
        fixture.SubscriptionStatus = "past_due";
        await live.Reconcile("cus_demo", "sub_test");
        Assert.False(await live.Active("cus_demo", "sub_test"));
        Assert.True(await test.Active("cus_demo", "sub_test"));
    });

    [Fact]
    public Task Stripe_refresh_advances_beyond_a_clock_skewed_legacy_sequence() => app.Run(async () =>
    {
        const long future = 900000000000000000;
        await new Billing("stripe-test", (_, _) => null).Reconcile(
            new Payment("cus_clock", "in_old", 123, future, "paid") { Subscription = "sub_test" });
        var gateway = new StripeGateway("sk_test_local", "whsec_local", Transport(new() { Customer = "cus_clock", SubscriptionStatus = "past_due" }));
        await gateway.Reconcile("cus_clock", "sub_test");
        Assert.False(await gateway.Active("cus_clock", "sub_test"));
        Assert.Equal(future + 1, Convert.ToInt64(await DB.Table("billing_subscriptions").Where("customer", "cus_clock")
            .Where("subscription", "sub_test").Value("sequence")));
    });

    [Fact]
    public Task Stripe_rechecks_a_stale_webhook_response_before_recording_receipt() => app.Run(async () =>
    {
        var slow = new StripeFixture { Customer = "cus_race" };
        var webhook = new StripeGateway("sk_test_local", "whsec_local", Transport(slow));
        var worker = new StripeGateway("sk_test_local", "whsec_local", Transport(new() { Customer = "cus_race", SubscriptionStatus = "canceled" }));
        slow.BeforeResponse = async () =>
        {
            slow.BeforeResponse = null;
            slow.SubscriptionStatus = "canceled";
            await worker.Reconcile("cus_race", "sub_test");
        };
        var evt = SignedSubscription(false, false, "cus_race", "evt_race");
        Task<bool> Linked(string customer, string subscription) => Task.FromResult(true);
        Assert.True(await webhook.Receive(evt.Bytes, evt.Signature, Linked));
        Assert.False(await webhook.Active("cus_race", "sub_test"));
        Assert.False(await webhook.Receive(evt.Bytes, evt.Signature, Linked));
        Assert.Equal(2, slow.Requests);
    });

    [Fact]
    public Task Stripe_contention_rolls_back_the_receipt_and_allows_a_later_delivery() => app.Run(async () =>
    {
        var fixture = new StripeFixture { Customer = "cus_busy" };
        var gateway = new StripeGateway("sk_test_local", "whsec_local", Transport(fixture));
        var worker = new StripeGateway("sk_test_local", "whsec_local",
            Transport(new() { Customer = "cus_busy", SubscriptionStatus = "past_due" }));
        await worker.Reconcile("cus_busy", "sub_test");
        fixture.BeforeResponse = () => worker.Reconcile("cus_busy", "sub_test");
        var evt = SignedSubscription(false, false, "cus_busy", "evt_busy");
        Task<bool> Deliver() => gateway.Receive(evt.Bytes, evt.Signature, (_, _) => Task.FromResult(true));
        await Assert.ThrowsAsync<System.Data.DBConcurrencyException>(Deliver);
        Assert.Equal(3, fixture.Requests);
        Assert.False(await gateway.Active("cus_busy", "sub_test"));
        Assert.False(await Inbox<Payment>.Processed("stripe-test", "evt_busy"));
        fixture.BeforeResponse = null;
        Assert.True(await Deliver());
        Assert.True(await gateway.Active("cus_busy", "sub_test"));
        Assert.False(await Deliver());
    });

    [Fact]
    public Task Failed_billing_event_rolls_back_receipt_and_can_be_retried() => app.Run(async () =>
    {
        var snapshot = new Payment("cus_retry", "", 123, 1, "paid") { Subscription = "sub_retry" };
        var billing = new Billing("retry-fixture", (_, _) => new("evt_retry", snapshot));
        await Assert.ThrowsAsync<ArgumentException>(() => billing.Receive([], "fixture"));
        Assert.False(await billing.Active("cus_retry"));
        snapshot = snapshot with { Invoice = "in_retry" };
        Assert.True(await billing.Receive([], "fixture"));
        Assert.True(await billing.Active("cus_retry", "sub_retry"));
        Assert.False(await billing.Receive([], "fixture"));
    });

    [Fact]
    public async Task Stripe_rejects_unrelated_checkouts_and_wrong_mode_invoices()
    {
        var gateway = new StripeGateway("sk_test_local", "whsec_local", Transport(new(invoiceLive: true, checkoutCustomer: "cus_other")));
        await Assert.ThrowsAsync<AuthorizationException>(() => gateway.Checkout("cus_demo", "price_test", 1,
            new("https://example.test/done"), new("https://example.test/back"), "request"));
        await Assert.ThrowsAsync<AuthorizationException>(() => gateway.Snapshot("cus_demo", "sub_test"));
    }

    [Fact]
    public Task Provider_reconciles_only_verified_order_and_amount() => app.Run(async () =>
    {
        var transport = new Stripe.SystemNetHttpClient(new HttpClient(new StripeFixture()), 0);
        var gateway = new StripeGateway("sk_test_local", "whsec_local", transport);
        Assert.Throws<ArgumentException>(() => new StripeGateway("sk_live_invalid", "whsec_local"));
        var checkout = await gateway.Checkout("cus_demo", "price_test", 1, new("https://example.test/done"), new("https://example.test/back"), "request");
        Assert.Equal("cs_test", checkout.Id);
        Assert.Equal(123, (await gateway.Snapshot("cus_demo", "sub_test")).Amount);
        await gateway.Reconcile("cus_demo", "sub_test");
        Assert.True(await gateway.Active("cus_demo"));
        Assert.Equal("re_demo", (await gateway.RefundPayment("cus_demo", "pi_demo", 50, "refund")).Id);
        await Assert.ThrowsAsync<AuthorizationException>(() => gateway.RefundPayment("cus_other", "pi_demo", 50, "invalid"));
        await gateway.ChangePrice("cus_demo", "sub_test", "si_demo", "price_new", true, "change");
        await Assert.ThrowsAsync<AuthorizationException>(() => gateway.ChangePrice("cus_demo", "sub_test", "other", "price_new", true, "invalid"));
        await gateway.CancelAtPeriodEnd("cus_demo", "sub_test", "cancel");
        await Assert.ThrowsAsync<AuthorizationException>(() => gateway.Reconcile("cus_other", "sub_test"));
        await Assert.ThrowsAnyAsync<Stripe.StripeException>(() => gateway.Receive([], "t=1,v1=invalid", (_, _) => Task.FromResult(true)));
        var epoch = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var json = System.Text.Json.JsonSerializer.Serialize(new
        {
            id = "evt_test_subscription", @object = "event", type = "customer.subscription.updated",
            api_version = Stripe.StripeConfiguration.ApiVersion, livemode = false,
            data = new { @object = new { id = "sub_test", @object = "subscription", customer = "cus_demo" } }
        });
        var mac = System.Security.Cryptography.HMACSHA256.HashData(Encoding.UTF8.GetBytes("whsec_local"),
            Encoding.UTF8.GetBytes($"{epoch}.{json}"));
        var signature = $"t={epoch},v1={Convert.ToHexStringLower(mac)}";
        var raw = Encoding.UTF8.GetBytes(json);
        Task<bool> Linked(string c, string s) => Task.FromResult(c == "cus_demo" && s == "sub_test");
        await Assert.ThrowsAsync<AuthorizationException>(() => gateway.Receive(raw, signature, (_, _) => Task.FromResult(false)));
        Assert.True(await gateway.Receive(raw, signature, Linked));
        Assert.False(await gateway.Receive(raw, signature, Linked));
    });

    [Fact]
    public Task Webhook_records_failures_and_replays_only_on_request() => app.Run(async () =>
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

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public Task Webhook_recovers_expired_attempts_without_automatic_replay(int attempt) => app.Run(async () =>
    {
        using var http = new HttpClient(new DeliveryFixture());
        var destination = $"interrupted-{attempt}";
        var outbox = new Outbox(new Dictionary<string, Uri> { [destination] = new("https://example.test") }, http);
        var id = await outbox.Enqueue(destination, "{}");
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        await DB.Table("webhook_outbox").Where("id", id).Update(new { attempts = attempt, retry_at = now + 60, result = "sending" });
        await DB.Table("webhook_attempts").Insert(new { delivery_id = id, attempt, result = "sending", started = now });
        Assert.Equal(0, await outbox.Drain());
        Assert.Empty(await outbox.Recent(destination, failuresOnly: true));
        await DB.Table("webhook_outbox").Where("id", id).Update(new { retry_at = 0L });
        Assert.Equal(attempt < 5 ? 1 : 0, await outbox.Drain());
        Assert.Equal(0, await outbox.Drain());
        var row = Assert.Single(await outbox.Recent(destination, failuresOnly: true));
        Assert.Equal(attempt < 5 ? "unavailable" : "unknown", row.Result);
        Assert.Equal("unknown", (await outbox.History(id)).Last().Result);
        if (attempt >= 5) await outbox.Send(id, replay: true);
        Assert.Equal(["unavailable", "unknown"], (await outbox.History(id)).Select(a => a.Result));
    });

    [Fact]
    public Task Webhook_recovers_partial_legacy_writes_only_for_registered_destinations() => app.Run(async () =>
    {
        using var http = new HttpClient(new DeliveryFixture());
        var outbox = new Outbox(new Dictionary<string, Uri> { ["partial"] = new("https://example.test") }, http);
        var other = new Outbox(new Dictionary<string, Uri> { ["other"] = new("https://example.test") }, http);
        var missing = await outbox.Enqueue("partial", "{}");
        var delivered = await outbox.Enqueue("partial", "{}");
        var started = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 120;
        await DB.Table("webhook_outbox").Where("destination", "partial")
            .Update(new { attempts = 5, retry_at = started + 60, result = "sending" });
        await DB.Table("webhook_attempts").Insert(new { delivery_id = delivered, attempt = 5, started, result = "sent" });
        await other.Drain();
        Assert.All(await outbox.Recent("partial"), row => Assert.Equal("sending", row.Result));
        await outbox.Send(delivered);
        Assert.Equal(0, await outbox.Drain());
        Assert.Equal("sent", (await outbox.Recent("partial")).Single(row => row.Id == delivered).Result);
        Assert.Equal(missing, Assert.Single(await outbox.Recent("partial", failuresOnly: true)).Id);
        var recovered = Assert.Single(await outbox.History(missing));
        Assert.Equal("unknown", recovered.Result);
        Assert.Equal(started, recovered.Started);
    });

    [Fact]
    public Task Rollback_cleans_original_and_image_conversion_runs_after_commit() => app.Run(async () =>
    {
        var disk = Storage.Fake();
        var library = new Library("sample", disk, _ => Task.FromResult(true));
        await Assert.ThrowsAsync<IOException>(() => DB.Transaction(async () =>
        {
            await library.Attach("p", "docs", "file", new MemoryStream([1]));
            throw new IOException();
        }));
        Assert.Empty(await disk.Files("media"));
        using var png = new MemoryStream(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
        var id = await library.AttachImage("p", "pictures", "cover.png", png);
        Assert.Equal(id, Assert.Single(await library.List("p", "pictures")).Id);
        await library.Thumbnail(id);
        await Assert.ThrowsAsync<AuthorizationException>(() => new Library("sample", disk, _ => Task.FromResult(false)).List("p", "pictures"));
        await using var thumbnail = await library.OpenThumbnail(id);
        using var image = Image.Read(thumbnail);
        Assert.True(image.Width <= 320);
        var workers = Storage.Fake("workers");
        png.Position = 0;
        var queued = await Library.QueueImage("sample", "workers", "p", "pictures", "queued.png", png);
        var job = new ThumbnailJob { Tenant = "sample", Disk = "workers", MediaId = queued };
        await job.Handle();
        await job.Handle();
        await using var converted = await new Library("sample", workers, _ => Task.FromResult(true)).OpenThumbnail(queued);
        Assert.True(converted.Length > 0);
        var stray = "media/" + Guid.NewGuid().ToString("N");
        await disk.Put(stray, "orphan");
        await disk.Put("media/keep", "unmanaged");
        var candidates = await Orphans.Scan(disk);
        Assert.Equal(stray, Assert.Single(candidates));
        await Orphans.Remove(disk, candidates);
        Assert.True(await disk.Exists("media/keep"));
        Assert.Empty(await Orphans.Scan(disk));
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteConnection("Data Source=:memory:");
            db.Open();
            var snapshot = Snapshot.Create(db, root.CreateSubdirectory("source").FullName, Path.Combine(root.FullName, "archive"));
            var receipt = await Replica.Upload(snapshot, disk);
            var broken = root.CreateSubdirectory("broken");
            File.WriteAllText(Path.Combine(broken.FullName, "backups"), "blocked");
            await Assert.ThrowsAsync<IOException>(() => Replica.Upload(snapshot, new LocalFilesystem(broken.FullName)));
            var target = Path.Combine(root.FullName, "restore");
            await Assert.ThrowsAsync<InvalidDataException>(() => Replica.Restore(receipt with { Sha256 = "" }, disk, target));
            await Replica.Restore(receipt, disk, target);
            Snapshot.Verify(target);
            Assert.True(Directory.Exists(Path.Combine(target, "files")));
        }
        finally { root.Delete(true); }
    });

    [Fact]
    public void Request_schema_maps_required_and_length()
    {
        var json = RequestSchema.Infer(typeof(SampleApp.Requests.PostRequest), _ => { });
        Assert.Contains("\"maxLength\":255", json);
        Assert.Contains("\"required\"", json);
    }

    [Fact]
    public void Retention_preserves_the_last_verified_snapshot()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var disk = root.CreateSubdirectory("disk").FullName;
            var archive = root.CreateSubdirectory("archive").FullName;
            using var db = new SqliteConnection("Data Source=:memory:");
            db.Open();
            Snapshot.Create(db, disk, archive);
            Snapshot.Create(db, disk, archive);
            Assert.Single(Retention.Prune(archive, 1));
            Assert.Equal(2, Retention.Inspect(archive).Count());
            Assert.Single(Retention.Prune(archive, 1, true));
            Assert.True(Assert.Single(Retention.Inspect(archive)).Valid);
        }
        finally { root.Delete(true); }
    }

    [IntegrationFact("DBZ_PLAYWRIGHT_DIR")]
    public async Task Invoice_has_two_pages_and_blocks_external_assets()
    {
        var dir = Environment.GetEnvironmentVariable("DBZ_PLAYWRIGHT_DIR");
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, "PRIVATE-FILE");
            var html = $"""
                <h1>Tagihan Indonesia</h1><p>Jumlah Rp 100.000</p>
                <iframe src="{new Uri(file).AbsoluteUri}"></iframe>
                <img src="http://{listener.LocalEndpoint}/asset.png">
                <h1 style="break-before:page">Rincian pembayaran</h1><p>Sisa Rp 25.000</p>
                """;
            var pdf = await new DotBlaze.Pdf.HtmlPdf(dir!, new("A5", 12, true, "Arial")).Render(html);
            using var invoice = UglyToad.PdfPig.PdfDocument.Open(pdf);
            Assert.Equal(2, invoice.NumberOfPages);
            Assert.Contains("Tagihan Indonesia", invoice.GetPage(1).Text);
            Assert.Contains("Rp 100.000", invoice.GetPage(1).Text);
            Assert.Contains("Rincian pembayaran", invoice.GetPage(2).Text);
            Assert.Contains("Rp 25.000", invoice.GetPage(2).Text);
            Assert.DoesNotContain("PRIVATE-FILE", invoice.GetPage(1).Text);
            Assert.False(listener.Pending());
        }
        finally { File.Delete(file); }
    }

    [IntegrationFact("DBZ_MEILI_URL")]
    public async Task Optional_local_index()
    {
        var url = Environment.GetEnvironmentVariable("DBZ_MEILI_URL")!;
        var root = new Uri(url);
        Assert.True(root.IsLoopback);
        var uid = "ops" + Guid.NewGuid().ToString("N");
        using var http = new HttpClient { BaseAddress = new(root, $"indexes/{uid}/") };
        var index = new MeiliIndex(http);
        async Task Wait()
        {
            for (var retry = 0; retry < 100; retry++)
            {
                var json = await http.GetStringAsync($"/tasks?indexUids={uid}&statuses=enqueued,processing,failed");
                if (System.Text.Json.JsonDocument.Parse(json).RootElement.GetProperty("results").GetArrayLength() == 0) return;
                await Task.Delay(100);
            }
            throw new TimeoutException("Index task failed.");
        }
        (await http.PostAsJsonAsync("/indexes", new { uid, primaryKey = "key" })).EnsureSuccessStatusCode();
        try
        {
            await Wait();
            (await http.PutAsJsonAsync("settings/filterable-attributes", new[] { "tenant" })).EnsureSuccessStatusCode();
            await Wait();
            await index.SaveBatch(Enumerable.Range(10, 500).Select(i => new Entry(i, 1, "Catalog")).ToArray(), default);
            await index.Save(new(5, 1, "Invoice"));
            await index.Save(new(6, 2, "Invoice"));
            await Wait();
            Assert.NotEmpty(await index.Match(1, "Catalog"));
            var page = await index.MatchPage(1, "Catalog", new(2, 10));
            Assert.Equal(10, page.Items.Count);
            Assert.True(page.HasMore);
            Assert.Equal(5, Assert.Single(await index.Match(1, "Invoice")));
            await index.Remove(1, 5);
            await Wait();
            Assert.Empty(await index.Match(1, "Invoice"));
        }
        finally { await http.DeleteAsync("/indexes/" + uid); }
    }
}
