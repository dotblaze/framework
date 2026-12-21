using System.Text;
using DotBlaze.Webhook;
using Stripe;
using Stripe.Checkout;

namespace DotBlaze.Cashier;

/// <summary>Test mode by default. Resolve IDs against the current tenant before calling this service.</summary>
public sealed class StripeGateway
{
    readonly StripeClient client;
    readonly string signingSecret;
    public bool IsLive { get; }
    string Provider => IsLive ? "stripe-live" : "stripe-test";

    public StripeGateway(string testKey, string signingSecret, Stripe.IHttpClient? transport = null)
        : this(testKey, signingSecret, false, transport) { }

    /// <summary>Explicitly enable real Stripe operations. Use the signing secret for the live endpoint.</summary>
    public static StripeGateway Live(string liveKey, string signingSecret, Stripe.IHttpClient? transport = null) =>
        new(liveKey, signingSecret, true, transport);

    StripeGateway(string key, string signingSecret, bool live, Stripe.IHttpClient? transport)
    {
        var mode = live ? "live" : "test";
        if (!(Prefixed(key, $"sk_{mode}_") || Prefixed(key, $"rk_{mode}_")) || !Prefixed(signingSecret, "whsec_"))
            throw new ArgumentException($"Use Stripe {mode} credentials and a webhook signing secret.");
        IsLive = live;
        client = new StripeClient(key, httpClient: transport);
        this.signingSecret = signingSecret;
    }

    static bool Prefixed(string value, string prefix) => value != null && value.StartsWith(prefix, StringComparison.Ordinal) &&
        value.Length > prefix.Length && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    static RequestOptions Request(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 255 || key.Any(c => c < ' ' || c > '~') || key != key.Trim())
            throw new ArgumentException("Invalid Stripe idempotency key.", nameof(key));
        return new() { IdempotencyKey = key };
    }

    static bool Redirect(Uri uri) => uri is { IsAbsoluteUri: true, Scheme: "https" } && uri.UserInfo.Length == 0;

    public async Task<Stripe.Checkout.Session> Checkout(string customer, string price, int quantity, Uri success, Uri cancel,
        string key, CancellationToken token = default)
    {
        if (!Prefixed(customer, "cus_") || !Prefixed(price, "price_") ||
            quantity is < 1 or > 100 || !Redirect(success) || !Redirect(cancel))
            throw new ArgumentException("Invalid checkout configuration.");
        var session = await new SessionService(client).CreateAsync(new SessionCreateOptions
        {
            Customer = customer, Mode = "subscription", SuccessUrl = success.AbsoluteUri, CancelUrl = cancel.AbsoluteUri,
            LineItems = [new SessionLineItemOptions { Price = price, Quantity = quantity }]
        }, Request(key), token);
        if (session.Livemode != IsLive || session.CustomerId != customer || session.Mode != "subscription" || !Prefixed(session.Id, "cs_"))
            throw new AuthorizationException();
        return session;
    }

    Subscription Check(Subscription current, string customer, string subscription) =>
        current.Livemode == IsLive && current.CustomerId == customer && current.Id == subscription
            ? current : throw new AuthorizationException();

    async Task<Subscription> Load(string customer, string subscription, CancellationToken token)
    {
        if (!Prefixed(customer, "cus_") || !Prefixed(subscription, "sub_")) throw new ArgumentException("Invalid subscription.");
        var current = await new SubscriptionService(client).GetAsync(subscription, new() { Expand = ["latest_invoice"] }, cancellationToken: token);
        return Check(current, customer, subscription);
    }

    public async Task<Refund> RefundPayment(string customer, string paymentIntent, long amount, string key,
        CancellationToken token = default)
    {
        var request = Request(key);
        if (!Prefixed(customer, "cus_") || !Prefixed(paymentIntent, "pi_") || amount <= 0)
            throw new ArgumentException("Invalid refund.");
        var payment = await new PaymentIntentService(client).GetAsync(paymentIntent, cancellationToken: token);
        if (payment.Livemode != IsLive || payment.CustomerId != customer || payment.Id != paymentIntent)
            throw new AuthorizationException();
        if (payment.Status != "succeeded" || payment.AmountReceived < amount)
            throw new ArgumentException("Payment is not eligible for this refund.");
        var refund = await new RefundService(client).CreateAsync(new RefundCreateOptions
        {
            PaymentIntent = paymentIntent, Amount = amount
        }, request, token);
        if (refund.PaymentIntentId != paymentIntent || refund.Amount != amount || !Prefixed(refund.Id, "re_"))
            throw new InvalidDataException("Unexpected Stripe refund response.");
        return refund;
    }

    public async Task ChangePrice(string customer, string subscription, string item, string price,
        bool prorate, string key, CancellationToken token = default)
    {
        var request = Request(key);
        if (!Prefixed(price, "price_")) throw new ArgumentException("Invalid price.");
        var current = await Load(customer, subscription, token);
        var line = current.Items?.Data?.SingleOrDefault(x => x.Id == item) ?? throw new AuthorizationException();
        var updated = await new SubscriptionService(client).UpdateAsync(subscription, new SubscriptionUpdateOptions
        {
            Items = [new SubscriptionItemOptions { Id = item, Price = price, Quantity = line.Quantity }],
            ProrationBehavior = prorate ? "create_prorations" : "none"
        }, request, token);
        Check(updated, customer, subscription);
    }

    public async Task CancelAtPeriodEnd(string customer, string subscription, string key, CancellationToken token = default)
    {
        var request = Request(key);
        await Load(customer, subscription, token);
        var updated = await new SubscriptionService(client).UpdateAsync(subscription, new() { CancelAtPeriodEnd = true }, request, token);
        Check(updated, customer, subscription);
    }

    /// <summary>Read-only observation. Its local timestamp is not a subscription revision.</summary>
    public Task<Payment> Snapshot(string customer, string subscription, CancellationToken token = default) =>
        Fetch(customer, subscription, DateTimeOffset.UtcNow.UtcTicks, token);

    async Task<Payment> Fetch(string customer, string subscription, long sequence, CancellationToken token)
    {
        var current = await Load(customer, subscription, token);
        var invoice = current.LatestInvoice ?? throw new InvalidDataException("Expected an expanded Stripe invoice.");
        if (invoice.Livemode != IsLive || invoice.CustomerId != customer ||
            invoice.Parent?.SubscriptionDetails?.SubscriptionId is { } owner && owner != subscription)
            throw new AuthorizationException();
        if (!Prefixed(invoice.Id, "in_") || invoice.AmountPaid < 0) throw new InvalidDataException("Invalid Stripe invoice.");
        var status = current.Status switch
        {
            "active" when invoice.Status == "paid" => "paid",
            "canceled" or "incomplete_expired" => "cancelled",
            "unpaid" or "past_due" => "failed",
            _ => "pending"
        };
        return new(customer, invoice.Id, invoice.AmountPaid, sequence, status) { Subscription = subscription };
    }

    public Task Reconcile(string customer, string subscription, CancellationToken token = default) =>
        Refresh(customer, subscription, async payment =>
        {
            await Accounts.ApplyRefresh(payment);
            return true;
        }, token);

    // Read before the network call. A competing commit invalidates the response and
    // the inbox receipt together, so retry with a fresh provider read.
    async Task<bool> Refresh(string customer, string subscription, Func<Payment, Task<bool>> commit, CancellationToken token)
    {
        for (var attempt = 1; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            var previous = await Accounts.SubscriptionSequence(customer, subscription);
            var payment = await Fetch(customer, subscription, checked(previous + 1), token);
            try { return await commit(payment); }
            catch (System.Data.DBConcurrencyException) when (attempt < 3 && DB.Connection().Context.Database.CurrentTransaction == null)
            {
                // The failed transaction has rolled back. Never retry inside a caller's transaction.
            }
            catch (System.Data.Common.DbException) when (previous == 0 && attempt < 3 && DB.Connection().Context.Database.CurrentTransaction == null)
            {
                // Two first-time refreshes can race on the unique subscription key.
                if (await Accounts.SubscriptionSequence(customer, subscription) == 0) throw;
            }
        }
    }

    Billing Accounts => new(Provider, (_, _) => null);
    public Task<bool> Active(string customer, string subscription) => Accounts.Active(customer, subscription);
    public Task<bool> Active(string customer) => Accounts.Active(customer);

    public async Task<bool> Receive(byte[] raw, string signature, Func<string, string, Task<bool>> linked, CancellationToken token = default)
    {
        var message = EventUtility.ConstructEvent(Encoding.UTF8.GetString(raw), signature, signingSecret);
        if (message.Livemode != IsLive || !Prefixed(message.Id, "evt_")) throw new AuthorizationException();
        if (message.Data.Object is Subscription sub && sub.Livemode != IsLive ||
            message.Data.Object is Invoice invoice && invoice.Livemode != IsLive ||
            message.Data.Object is Stripe.Checkout.Session checkout && checkout.Livemode != IsLive)
            throw new AuthorizationException();
        var pair = message.Data.Object switch
        {
            Subscription s => (s.CustomerId, s.Id),
            Invoice i => (i.CustomerId, i.Parent?.SubscriptionDetails?.SubscriptionId),
            Stripe.Checkout.Session s => (s.CustomerId, s.SubscriptionId),
            _ => (null, null)
        };
        if (pair.Item1 is not { } customer || pair.Item2 is not { } subscription) return false;
        if (!await linked(customer, subscription)) throw new AuthorizationException();
        if (await Inbox<Payment>.Processed(Provider, message.Id)) return false;
        // Refresh authoritative state instead of trusting a delayed event's status.
        return await Refresh(customer, subscription, snapshot =>
            new Inbox<Payment>(Provider, (_, _) => new(message.Id, snapshot)).Receive(raw, signature, Accounts.ApplyRefresh), token);
    }
}
