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
    public async Task<bool> Receive(byte[] raw, string signature, Func<T, Task> apply)
    {
        var message = verify(raw, signature) ?? throw new AuthorizationException();
        if (string.IsNullOrWhiteSpace(message.Id)) throw new ArgumentException("Missing event id.");
        var accepted = false;
        await DB.Transaction(async () =>
        {
            if (await DB.Table("webhook_inbox").Where("source", source).Where("event_key", message.Id).Exists()) return;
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
        var due = await DB.Table("webhook_outbox").WhereIn("destination", destinations.Keys)
            .Where("retry_at", "<=", DateTimeOffset.UtcNow.ToUnixTimeSeconds()).Where("attempts", "<", 5)
            .Where("result", "<>", "sent").OrderBy("id").Limit(limit).Get<Delivery>();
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
        if (row.RetryAt > now || !replay && (row.Result == "sent" || row.Attempts >= 5)) return;
        var target = Resolve(row.Destination);
        var attempt = row.Attempts + 1;
        if (await Row(id).Where("attempts", row.Attempts).Update(new { attempts = attempt, retry_at = now + 60, result = "sending" }) != 1) return;
        await DB.Table("webhook_attempts").Insert(new { delivery_id = id, attempt, started = now, result = "sending" });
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
        await DB.Table("webhook_attempts").Where("delivery_id", id).Where("attempt", attempt).Update(new { result });
        await Row(id).Where("attempts", attempt).Update(new { result, retry_at = result == "sent" ? 0L : now + 30 * Math.Min(attempt, 10) });
    }
}
