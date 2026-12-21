using System.Text;

[assembly: DotBlaze.DotBlazePackage]
namespace DotBlaze.Webhook;

[Migration("2026_12_22_000004_webhooks")]
public sealed class WebhookMigration : Migration
{
    public override void Up()
    {
        Schema.Create("webhook_inbox", t =>
        {
            t.Id(); t.String("source", 96); t.String("event_key", 128); t.Unique("source", "event_key");
        });
        Schema.Create("webhook_outbox", t =>
        {
            t.Id(); t.String("destination"); t.Text("payload"); t.Integer("attempts"); t.String("result"); t.BigInteger("retry_at");
        });
    }
    public override void Down() { Schema.DropIfExists("webhook_outbox"); Schema.DropIfExists("webhook_inbox"); }
}

public sealed record Verified<T>(string Id, T Event);
public sealed class Inbox<T>(string source, Func<byte[], string, Verified<T>?> verify)
{
    public static Task<bool> Processed(string source, string id) =>
        DB.Table("webhook_inbox").Where("source", source).Where("event_key", id).Exists();

    public async Task<bool> Receive(byte[] raw, string signature, Func<T, Task> apply)
    {
        var message = verify(raw, signature) ?? throw new AuthorizationException();
        if (string.IsNullOrWhiteSpace(message.Id)) throw new ArgumentException("Missing event id.");
        var accepted = false;
        await DB.Transaction(async () =>
        {
            if (await Processed(source, message.Id)) return;
            await DB.Table("webhook_inbox").Insert(new { source, event_key = message.Id });
            await apply(message.Event);
            accepted = true;
        });
        return accepted;
    }
}

public sealed class Delivery
{
    public long Id { get; set; }
    public string Destination { get; set; } = "";
    public string Payload { get; set; } = "";
    public int Attempts { get; set; }
    public string Result { get; set; } = "";
    public long RetryAt { get; set; }
}

public sealed class Outbox(IReadOnlyDictionary<string, Uri> destinations, HttpClient? transport = null)
{
    const int MaxAttempts = 5;
    const int LeaseSeconds = 60;
    static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(10) };
    public async Task<List<Delivery>> Recent(string destination, int limit = 25, bool failuresOnly = false)
    {
        Resolve(destination);
        if (limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit));
        var rows = DB.Table("webhook_outbox").Where("destination", destination)
            .Select("id", "destination", "attempts", "result", "retry_at");
        if (failuresOnly) rows.Where("result", "<>", "sent").Where("result", "<>", "pending").Where("result", "<>", "sending");
        return await rows.OrderByDesc("id").Limit(limit).Get<Delivery>();
    }

    public async Task<int> Drain(int limit = 50)
    {
        if (limit is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(limit));
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        TableQuery Due() => DB.Table("webhook_outbox").WhereIn("destination", destinations.Keys)
            .Where("retry_at", "<=", now).OrderBy("id").Limit(limit);
        // Exhausted leases still need reconciliation, but never consume a retry slot.
        var expired = await Due().Where("attempts", ">=", MaxAttempts).Where("result", "sending")
            .Select("id", "attempts", "retry_at").Get<Delivery>();
        foreach (var row in expired) await Recover(row);
        var due = await Due().Where("attempts", "<", MaxAttempts).Where("result", "<>", "sent")
            .Select("id").Get<Delivery>();
        foreach (var delivery in due) await Send(delivery.Id);
        return due.Count;
    }

    public async Task<List<Attempt>> History(long id)
    {
        var delivery = await Row(id).First<Delivery>() ?? throw new AuthorizationException();
        Resolve(delivery.Destination);
        return await DB.Table("webhook_attempts").Where("delivery_id", id)
            .Select("delivery_id", "attempt as attempt_number", "result", "started").OrderByDesc("attempt").Get<Attempt>();
    }

    static TableQuery Row(long id) => DB.Table("webhook_outbox").Where("id", id);
    static TableQuery HistoryRow(long id, int attempt) => DB.Table("webhook_attempts")
        .Where("delivery_id", id).Where("attempt", attempt);

    static Task Recover(Delivery row) => DB.Transaction(async () =>
    {
        // Older workers wrote history and outbox separately. Preserve any known outcome.
        if (await Row(row.Id).Where("attempts", row.Attempts).Where("result", "sending").Where("retry_at", row.RetryAt)
            .Update(new { result = "unknown", retry_at = 0L }) != 1) return;
        var previous = await HistoryRow(row.Id, row.Attempts).Value("result") as string;
        if (previous == null)
            await DB.Table("webhook_attempts").Insert(new { delivery_id = row.Id, attempt = row.Attempts,
                started = Math.Max(0L, row.RetryAt - LeaseSeconds), result = "unknown" });
        else if (previous == "sending")
            await HistoryRow(row.Id, row.Attempts).Update(new { result = "unknown" });
        else
            await Row(row.Id).Update(new { result = previous });
    });

    Uri Resolve(string name) => destinations.TryGetValue(name, out var uri) && uri.Scheme == "https" && uri.UserInfo == ""
        ? uri : throw new AuthorizationException();

    public Task<long> Enqueue(string destination, string payload)
    {
        Resolve(destination);
        return DB.Table("webhook_outbox").InsertGetId(new { destination, payload, attempts = 0, result = "pending", retry_at = 0L });
    }

    public async Task Send(long id, bool replay = false)
    {
        var row = await Row(id).First<Delivery>() ?? throw new ArgumentException("Unknown delivery.");
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (row.RetryAt > now) return;
        var target = Resolve(row.Destination);
        if (row.Result == "sending")
        {
            var expiredAttempt = row.Attempts;
            await Recover(row);
            row = await Row(id).First<Delivery>() ?? throw new ArgumentException("Unknown delivery.");
            if (row.Attempts != expiredAttempt || row.RetryAt > now || row.Result == "sending") return;
        }
        if (!replay && (row.Result == "sent" || row.Attempts >= MaxAttempts)) return;
        var attempt = row.Attempts + 1;
        var claimed = false;
        await DB.Transaction(async () =>
        {
            if (await Row(id).Where("attempts", row.Attempts).Where("result", row.Result)
                .Update(new { attempts = attempt, retry_at = now + LeaseSeconds, result = "sending" }) != 1) return;
            await DB.Table("webhook_attempts").Insert(new { delivery_id = id, attempt, started = now, result = "sending" });
            claimed = true;
        });
        if (!claimed) return;
        string result;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, target)
                { Content = new StringContent(row.Payload, Encoding.UTF8, "application/json") };
            request.Headers.Add("Idempotency-Key", $"delivery-{id}");
            using var response = await (transport ?? Client).SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            result = response.IsSuccessStatusCode ? "sent" : ((int)response.StatusCode).ToString();
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException) { result = "unavailable"; }
        await DB.Transaction(async () =>
        {
            if (await Row(id).Where("attempts", attempt).Where("result", "sending")
                .Update(new { result, retry_at = result == "sent" ? 0L : now + 30 * Math.Min(attempt, 10) }) == 1)
                await HistoryRow(id, attempt).Update(new { result });
        });
    }
}
