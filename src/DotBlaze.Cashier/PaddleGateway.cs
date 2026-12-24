using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using DotBlaze.Webhook;

namespace DotBlaze.Cashier;

/// <summary>A transaction the customer still has to pay. The URL opens Paddle's checkout on your default payment link.</summary>
public sealed record PaddleCheckout(string Transaction, Uri? Url);

/// <summary>
/// Paddle Billing. The sandbox by default. Resolve IDs against the current tenant before calling this service. Paddle has no
/// idempotency keys: after a timeout, look at the state in Paddle before you repeat a refund or checkout.
/// </summary>
public sealed class PaddleGateway
{
    static readonly TimeSpan SignatureAge = TimeSpan.FromMinutes(5);
    readonly string key, signingSecret;
    public bool IsLive { get; }
    string Provider => IsLive ? "paddle-live" : "paddle-sandbox";

    public PaddleGateway(string sandboxKey, string signingSecret) : this(sandboxKey, signingSecret, false) { }

    /// <summary>Explicitly enable real Paddle operations. Use the secret key of the live notification destination.</summary>
    public static PaddleGateway Live(string liveKey, string signingSecret) => new(liveKey, signingSecret, true);

    PaddleGateway(string key, string signingSecret, bool live)
    {
        // Keys made before May 2025 have no prefix; Paddle itself refuses those on the wrong environment.
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(signingSecret) || key.StartsWith(live ? "pdl_sdbx_" : "pdl_live_", StringComparison.Ordinal))
            throw new ArgumentException($"Use a Paddle {(live ? "live" : "sandbox")} API key and the secret key of a notification destination.");
        (this.key, this.signingSecret, IsLive) = (key, signingSecret, live);
    }

    static bool Prefixed(string? value, string prefix) => value != null && value.StartsWith(prefix, StringComparison.Ordinal) &&
        value.Length > prefix.Length && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    PendingRequest Http() => DotBlaze.Http.WithToken(key).WithHeaders(new Dictionary<string, object?> { ["Paddle-Version"] = "1" })
        .AcceptJson().BaseUrl(IsLive ? "https://api.paddle.com" : "https://sandbox-api.paddle.com");

    static JsonNode Data(HttpResponse response) => response.Throw().Json()?["data"] ?? throw new InvalidDataException("Unexpected Paddle response.");
    static string? Text(JsonNode? node, string name) => node?[name]?.ToString();

    /// <summary>Create the Paddle customer of an email address, or find the one that exists. Returns its ctm_ id.</summary>
    public async Task<string> Customer(string email, string? name = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        var response = await Http().Post("/customers", new Dictionary<string, string?> { ["email"] = email, ["name"] = name });
        var customer = response.Status == 409
            ? Data(await Http().Get("/customers", new { email, status = "active,archived" })).AsArray().FirstOrDefault()
            : Data(response);
        return Text(customer, "id") is { } id && Prefixed(id, "ctm_") && string.Equals(Text(customer, "email"), email, StringComparison.OrdinalIgnoreCase)
            ? id : throw new InvalidDataException("Unexpected Paddle customer.");
    }

    /// <summary>Start a checkout. A recurring price creates a subscription once it is paid.</summary>
    public async Task<PaddleCheckout> Checkout(string customer, string price, int quantity = 1, object? customData = null)
    {
        if (!Prefixed(customer, "ctm_") || !Prefixed(price, "pri_") || quantity is < 1 or > 100) throw new ArgumentException("Invalid checkout configuration.");
        var transaction = Data(await Http().Post("/transactions", new Dictionary<string, object?>
        {
            ["customer_id"] = customer, ["items"] = new[] { new { price_id = price, quantity } }, ["custom_data"] = customData,
        }));
        if (Text(transaction, "customer_id") != customer || Text(transaction, "id") is not { } id || !Prefixed(id, "txn_")) throw new AuthorizationException();
        var url = Text(transaction["checkout"], "url");
        return new(id, url is null ? null : new Uri(url));
    }

    /// <summary>A signed-in link to Paddle's customer portal, where customers change their payment method and see invoices. Do not store it.</summary>
    public async Task<Uri> Portal(string customer, params string[] subscriptions)
    {
        if (!Prefixed(customer, "ctm_") || subscriptions.Any(s => !Prefixed(s, "sub_"))) throw new ArgumentException("Invalid customer or subscription.");
        foreach (var subscription in subscriptions) await Load(customer, subscription);
        var session = Data(await Http().Post($"/customers/{customer}/portal-sessions", new Dictionary<string, object?> { ["subscription_ids"] = subscriptions.Length > 0 ? subscriptions : null }));
        return new Uri(session["urls"]?["general"]?["overview"]?.ToString() ?? throw new InvalidDataException("Unexpected Paddle portal session."));
    }

    static JsonNode Check(JsonNode subscription, string customer, string id) =>
        Text(subscription, "id") == id && Text(subscription, "customer_id") == customer ? subscription : throw new AuthorizationException();

    async Task<JsonNode> Load(string customer, string subscription)
    {
        if (!Prefixed(customer, "ctm_") || !Prefixed(subscription, "sub_")) throw new ArgumentException("Invalid subscription.");
        return Check(Data(await Http().Get($"/subscriptions/{subscription}")), customer, subscription);
    }

    /// <summary>
    /// Ask Paddle to refund a paid transaction: all of it, or an <paramref name="amount"/> in the currency's smallest unit of one
    /// line item. Returns the adj_ id; Paddle approves most refunds later, so this does not mean the money is on its way.
    /// </summary>
    public async Task<string> RefundPayment(string customer, string transaction, string reason, long? amount = null, string? item = null)
    {
        if (!Prefixed(customer, "ctm_") || !Prefixed(transaction, "txn_") || amount is <= 0 || string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("Invalid refund.");
        var payment = Data(await Http().Get($"/transactions/{transaction}"));
        if (Text(payment, "id") != transaction || Text(payment, "customer_id") != customer) throw new AuthorizationException();
        if (Text(payment, "status") != "completed") throw new ArgumentException("Payment is not eligible for this refund.");

        var body = new Dictionary<string, object?> { ["action"] = "refund", ["transaction_id"] = transaction, ["reason"] = reason };
        if (amount is null) body["type"] = "full";
        else
        {
            var lines = payment["details"]?["line_items"]?.AsArray() ?? [];
            var line = item is not null ? lines.SingleOrDefault(l => Text(l, "id") == item) ?? throw new AuthorizationException()
                : lines.Count == 1 ? lines[0] : throw new ArgumentException("Name the line item to refund: this transaction has several.", nameof(item));
            if (Amount(line?["totals"], "total") < amount) throw new ArgumentException("Payment is not eligible for this refund.");
            body["type"] = "partial";
            body["items"] = new[] { new { item_id = Text(line, "id"), type = "partial", amount = amount.Value.ToString(CultureInfo.InvariantCulture) } };
        }
        var adjustment = Data(await Http().Post("/adjustments", body));
        return Text(adjustment, "transaction_id") == transaction && Text(adjustment, "id") is { } id && Prefixed(id, "adj_")
            ? id : throw new InvalidDataException("Unexpected Paddle refund response.");
    }

    // Paddle sends amounts as text in the smallest unit.
    static long Amount(JsonNode? totals, string name) =>
        long.TryParse(Text(totals, name), NumberStyles.None, CultureInfo.InvariantCulture, out var amount) ? amount : throw new InvalidDataException("Invalid Paddle amount.");

    /// <summary>Replace one price of a subscription by another, keeping its quantity and the other items.</summary>
    /// <param name="prorate">Bill the difference now; otherwise the new price is billed from the next period.</param>
    public Task ChangePrice(string customer, string subscription, string from, string to, bool prorate) =>
        ChangeItems(customer, subscription, from, to, null, prorate);

    public Task ChangeQuantity(string customer, string subscription, string price, int quantity, bool prorate) => quantity is < 1 or > 100
        ? throw new ArgumentException("Invalid quantity.") : ChangeItems(customer, subscription, price, price, quantity, prorate);

    async Task ChangeItems(string customer, string subscription, string from, string to, int? quantity, bool prorate)
    {
        if (!Prefixed(from, "pri_") || !Prefixed(to, "pri_")) throw new ArgumentException("Invalid price.");
        var items = (await Load(customer, subscription))["items"]?.AsArray().Select(i => (Price: Text(i?["price"], "id")!, Quantity: i!["quantity"]!.GetValue<int>())).ToList() ?? [];
        if (items.Count(i => i.Price == from) != 1) throw new AuthorizationException();
        // Paddle takes the complete list: an item left out would be removed from the subscription.
        var updated = Data(await Http().Patch($"/subscriptions/{subscription}", new
        {
            items = items.Select(i => new { price_id = i.Price == from ? to : i.Price, quantity = i.Price == from ? quantity ?? i.Quantity : i.Quantity }),
            proration_billing_mode = prorate ? "prorated_immediately" : "full_next_billing_period",
        }));
        Check(updated, customer, subscription);
    }

    public Task CancelAtPeriodEnd(string customer, string subscription) => Act(customer, subscription, "cancel", new { effective_from = "next_billing_period" });
    public Task CancelNow(string customer, string subscription) => Act(customer, subscription, "cancel", new { effective_from = "immediately" });
    /// <summary>Stop billing from the end of the period until <see cref="Resume"/>.</summary>
    public Task PauseAtPeriodEnd(string customer, string subscription) => Act(customer, subscription, "pause", new { effective_from = "next_billing_period" });
    /// <summary>Resume a paused subscription now, which bills a new period.</summary>
    public Task Resume(string customer, string subscription) => Act(customer, subscription, "resume", new { effective_from = "immediately" });

    async Task Act(string customer, string subscription, string action, object body)
    {
        await Load(customer, subscription);
        Check(Data(await Http().Post($"/subscriptions/{subscription}/{action}", body)), customer, subscription);
    }

    /// <summary>Take back a cancellation or pause that waits for the end of the period.</summary>
    public async Task KeepSubscription(string customer, string subscription)
    {
        await Load(customer, subscription);
        Check(Data(await Http().Patch($"/subscriptions/{subscription}", new Dictionary<string, object?> { ["scheduled_change"] = null })), customer, subscription);
    }

    /// <summary>Read-only observation. Its local timestamp is not a subscription revision.</summary>
    public Task<Payment> Snapshot(string customer, string subscription) => Fetch(customer, subscription, DateTimeOffset.UtcNow.UtcTicks);

    async Task<Payment> Fetch(string customer, string subscription, long sequence)
    {
        var current = await Load(customer, subscription);
        var latest = Data(await Http().Get("/transactions", new Dictionary<string, object?>
        {
            ["subscription_id"] = subscription, ["status"] = "completed,paid,past_due", ["order_by"] = "created_at[DESC]", ["per_page"] = "1",
        })).AsArray().FirstOrDefault();
        if (latest is not null && (Text(latest, "subscription_id") != subscription || Text(latest, "customer_id") != customer)) throw new AuthorizationException();
        var paid = Text(latest, "status") is "completed" or "paid";
        var status = Text(current, "status") switch
        {
            "active" => "paid",
            "canceled" => "cancelled",
            "past_due" or "paused" => "failed",
            _ => "pending",   // trialing
        };
        return new(customer, Text(latest, "id") ?? subscription, paid ? Amount(latest!["details"]?["totals"], "grand_total") : 0, sequence, status) { Subscription = subscription };
    }

    public Task Reconcile(string customer, string subscription, CancellationToken token = default) =>
        Accounts.Refresh(customer, subscription, sequence => Fetch(customer, subscription, sequence), async payment =>
        {
            await Accounts.ApplyRefresh(payment);
            return true;
        }, token);

    Billing Accounts => new(Provider, (_, _) => null);
    public Task<bool> Active(string customer, string subscription) => Accounts.Active(customer, subscription);
    public Task<bool> Active(string customer) => Accounts.Active(customer);

    /// <summary>
    /// Handle a webhook: pass the unmodified body and the Paddle-Signature header. <paramref name="linked"/> checks that the
    /// customer and subscription belong to an account of yours. False: a repeated event, or one about something else.
    /// </summary>
    public async Task<bool> Receive(byte[] raw, string signature, Func<string, string, Task<bool>> linked, CancellationToken token = default)
    {
        if (!Verify(raw, signature)) throw new AuthorizationException();
        var message = JsonNode.Parse(raw);
        if (Text(message, "event_id") is not { } id || !Prefixed(id, "evt_")) throw new AuthorizationException();
        var data = message!["data"];
        var subscription = Text(message, "event_type")?.Split('.')[0] switch
        {
            "subscription" => Text(data, "id"),
            "transaction" => Text(data, "subscription_id"),
            _ => null,
        };
        if (subscription is null || Text(data, "customer_id") is not { } customer) return false;
        if (!await linked(customer, subscription)) throw new AuthorizationException();
        if (await Inbox<Payment>.Processed(Provider, id)) return false;
        // Refresh authoritative state instead of trusting a delayed event's status.
        return await Accounts.Refresh(customer, subscription, sequence => Fetch(customer, subscription, sequence), snapshot =>
            new Inbox<Payment>(Provider, (_, _) => new(id, snapshot)).Receive(raw, signature, Accounts.ApplyRefresh), token);
    }

    // "ts=1700000000;h1=<hex>": the HMAC of "ts:body". There are several h1 while a secret is being rotated.
    bool Verify(byte[] raw, string signature)
    {
        var parts = (signature ?? "").Split(';').Select(p => p.Split('=', 2)).Where(p => p.Length == 2).ToList();
        if (parts.FirstOrDefault(p => p[0] == "ts")?[1] is not { } text || !long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)) return false;
        if (Math.Abs(Date.UtcNow.ToUnixTimeSeconds() - seconds) > SignatureAge.TotalSeconds) return false;
        var expected = Encoding.ASCII.GetBytes(Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(signingSecret), (byte[])[.. Encoding.ASCII.GetBytes(text + ":"), .. raw])));
        return parts.Any(p => p[0] == "h1" && CryptographicOperations.FixedTimeEquals(expected, Encoding.ASCII.GetBytes(p[1])));
    }
}
