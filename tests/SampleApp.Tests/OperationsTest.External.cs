using Amazon.S3;
using Microsoft.Data.Sqlite;
using DotBlaze.AI.Panel;
using DotBlaze;
using DotBlaze.Backup;

namespace SampleApp.Tests;

public sealed partial class OperationsTest
{
    sealed class LiveProviderFactAttribute : FactAttribute
    {
        public LiveProviderFactAttribute(string flag, params string[] required)
        {
            if (Environment.GetEnvironmentVariable(flag) != "1")
                Skip = $"Requires {flag}=1.";
            else
                foreach (var name in required)
                    if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(name)))
                        throw new InvalidOperationException($"{flag} requires {name}.");
        }
    }

    [LiveProviderFact("DOTBLAZE_LIVE_AI", "OPENAI_API_KEY")]
    public Task Live_provider_summarizes_synthetic_titles() => app.Run(async () =>
    {
        var reader = new Reader("demo", () => Task.FromResult(true),
            _ => Task.FromResult<IEnumerable<Source>>([new("demo", "Stationery invoice", "/invoice/1")]),
            async prompt => (await Ai.Agent("Summarize in one sentence.").Prompt(prompt, provider: "openai",
                model: Environment.GetEnvironmentVariable("DOTBLAZE_LIVE_OPENAI_MODEL") ?? "gpt-4.1-mini")).Text);
        var answer = await reader.Ask("invoice");
        Assert.False(string.IsNullOrWhiteSpace(answer.Text));
        Assert.Equal("/invoice/1", Assert.Single(answer.Links));
    });

    [LiveProviderFact("DBZ_LIVE_ALGOLIA", "DBZ_ALGOLIA_APP", "DBZ_ALGOLIA_INDEX", "DBZ_ALGOLIA_KEY")]
    public async Task Hosted_algolia_indexes_updates_and_removes_scoped_records()
    {
        var appId = Environment.GetEnvironmentVariable("DBZ_ALGOLIA_APP")!;
        var name = Environment.GetEnvironmentVariable("DBZ_ALGOLIA_INDEX")!;
        Assert.Matches("^[A-Za-z0-9]+$", appId);
        Assert.Matches("^[A-Za-z0-9_-]+$", name);
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri($"https://{appId}.algolia.net/1/indexes/{name}/"),
            Timeout = TimeSpan.FromSeconds(15)
        };
        client.DefaultRequestHeaders.Add("X-Algolia-Application-Id", appId);
        client.DefaultRequestHeaders.Add("X-Algolia-API-Key", Environment.GetEnvironmentVariable("DBZ_ALGOLIA_KEY"));
        var index = new DotBlaze.Scout.AlgoliaIndex(client);
        var tenant = Random.Shared.NextInt64(1, long.MaxValue - 1);
        var id = Random.Shared.NextInt64(1, long.MaxValue);
        var word = Guid.NewGuid().ToString("N");
        async Task WaitFor(long scope, string term, bool present)
        {
            for (var attempt = 0; attempt < 30; attempt++)
            {
                var hits = await index.Match(scope, term);
                if (present ? hits.SequenceEqual([id]) : hits.Length == 0) return;
                await Task.Delay(1000);
            }
            Assert.Fail("Algolia did not converge to the expected tenant results.");
        }
        try
        {
            await index.SaveBatch([new(id, tenant, word), new(id, tenant + 1, word)], default);
            await WaitFor(tenant, word, true);
            await WaitFor(tenant + 1, word, true);
            var updated = Guid.NewGuid().ToString("N");
            await index.Save(new(id, tenant, updated));
            await WaitFor(tenant, updated, true);
            await WaitFor(tenant, word, false);
            await index.Remove(tenant, id);
            await WaitFor(tenant, updated, false);
            await WaitFor(tenant + 1, word, true);
        }
        finally
        {
            await Task.WhenAll(index.Remove(tenant, id), index.Remove(tenant + 1, id));
        }
    }

    [LiveProviderFact("DBZ_LIVE_STRIPE_TEST", "DBZ_STRIPE_TEST_KEY", "DBZ_STRIPE_CUSTOMER", "DBZ_STRIPE_SUBSCRIPTION")]
    public async Task Stripe_test_mode_reads_an_existing_subscription()
    {
        var customer = Environment.GetEnvironmentVariable("DBZ_STRIPE_CUSTOMER")!;
        var subscription = Environment.GetEnvironmentVariable("DBZ_STRIPE_SUBSCRIPTION")!;
        Assert.Matches("^cus_[a-zA-Z0-9]+$", customer);
        Assert.Matches("^sub_[a-zA-Z0-9]+$", subscription);
        // Snapshot only reads a subscription. This test never receives webhooks or initiates a payment.
        var gateway = new DotBlaze.Cashier.StripeGateway(Environment.GetEnvironmentVariable("DBZ_STRIPE_TEST_KEY")!,
            "whsec_unused_for_snapshot");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var snapshot = await gateway.Snapshot(customer, subscription, timeout.Token);
        Assert.Equal(customer, snapshot.Customer);
        Assert.Equal(subscription, snapshot.Subscription);
        Assert.StartsWith("in_", snapshot.Invoice);
        Assert.Contains(snapshot.Status, new[] { "paid", "cancelled", "failed", "pending" });
    }

    [LiveProviderFact("DBZ_STRIPE_TEST_CHECKOUT", "DBZ_STRIPE_TEST_KEY", "DBZ_STRIPE_CUSTOMER", "DBZ_STRIPE_TEST_PRICE")]
    public async Task Stripe_test_checkout_reuses_one_session_on_retry()
    {
        var gateway = new DotBlaze.Cashier.StripeGateway(Environment.GetEnvironmentVariable("DBZ_STRIPE_TEST_KEY")!,
            "whsec_unused_for_checkout");
        var customer = Environment.GetEnvironmentVariable("DBZ_STRIPE_CUSTOMER")!;
        var price = Environment.GetEnvironmentVariable("DBZ_STRIPE_TEST_PRICE")!;
        var key = "dbz-checkout-" + Guid.NewGuid().ToString("N");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        Task<Stripe.Checkout.Session> Start() => gateway.Checkout(customer, price, 1,
            new("https://example.com/done"), new("https://example.com/back"), key, timeout.Token);
        var first = await Start();
        Assert.False(first.Livemode);
        Assert.Equal(first.Id, (await Start()).Id);
    }

    [LiveProviderFact("DBZ_LIVE_GEOCODING")]
    public async Task Live_geocoder_locates_a_public_city()
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            { Timeout = TimeSpan.FromSeconds(15) };
        var point = await new DotBlaze.Geography.OpenMeteoGeocoder(http).Locate("Jakarta");
        Assert.NotNull(point);
        Assert.InRange(point.Value.KilometersTo(new(-6.2, 106.8)), 0, 50);
    }

    [LiveProviderFact("DBZ_LIVE_S3", "DBZ_RESTORE_TEST_BUCKET")]
    public async Task Private_cloud_replica_round_trip()
    {
        using var client = new AmazonS3Client();
        Assert.True(string.IsNullOrEmpty(client.Config.ServiceURL), "Use AWS regional S3 for the cloud check.");
        var store = new DotBlaze.Drivers.S3Filesystem(client, Environment.GetEnvironmentVariable("DBZ_RESTORE_TEST_BUCKET")!,
            "dotblaze-tests", null, null, false, client.Config.RegionEndpoint.SystemName);
        await RestoreReplica(store);
    }

    [LiveProviderFact("DBZ_LOCAL_RESTORE", "DOTBLAZE_TEST_S3_ENDPOINT")]
    public async Task Local_replica_round_trip()
    {
        var endpoint = new Uri(Environment.GetEnvironmentVariable("DOTBLAZE_TEST_S3_ENDPOINT")!);
        Assert.True(endpoint.IsLoopback);
        using var client = new AmazonS3Client("minioadmin", "minioadmin", new AmazonS3Config
        {
            ServiceURL = endpoint.AbsoluteUri, ForcePathStyle = true, AuthenticationRegion = "us-east-1",
            RequestChecksumCalculation = Amazon.Runtime.RequestChecksumCalculation.WHEN_REQUIRED
        });
        await RestoreReplica(new DotBlaze.Drivers.S3Filesystem(client, "dotblaze", "dotblaze-tests",
            null, endpoint.AbsoluteUri, true, "us-east-1") { Chunked = false });
    }

    static async Task RestoreReplica(DotBlaze.Drivers.S3Filesystem store)
    {
        using var dir = new Scratch();
        var disk = Directory.CreateDirectory(Path.Combine(dir.Path, "files")).FullName;
        File.WriteAllText(Path.Combine(disk, "invoice.txt"), "sample invoice");
        using var source = new SqliteConnection("Data Source=:memory:");
        source.Open();
        using var command = source.CreateCommand();
        command.CommandText = "CREATE TABLE invoices (id INTEGER PRIMARY KEY); INSERT INTO invoices VALUES (27)";
        command.ExecuteNonQuery();
        var archive = Snapshot.Create(source, disk, Path.Combine(dir.Path, "archive"));
        var receipt = await Replica.Upload(archive, store);
        try
        {
            var restored = Path.Combine(dir.Path, "restored");
            await Replica.Restore(receipt, store, restored);
            Snapshot.Verify(restored);
            Assert.Equal("sample invoice", File.ReadAllText(Path.Combine(restored, "files", "invoice.txt")));
            using var database = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(restored, "data.db"), Mode = SqliteOpenMode.ReadOnly, Pooling = false
            }.ToString());
            database.Open();
            using var query = database.CreateCommand();
            query.CommandText = "SELECT id FROM invoices";
            Assert.Equal(27L, query.ExecuteScalar());
        }
        finally { await store.Delete($"backups/{receipt.Id}.zip"); }
    }
}
