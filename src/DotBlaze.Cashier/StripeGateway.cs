using System.Text;
using DotBlaze.Webhook;
using Stripe;
using Stripe.Checkout;

namespace DotBlaze.Cashier;

/// <summary>Test mode only. Resolve customer and subscription IDs against the current tenant before calling this service.</summary>
public sealed class StripeGateway
{
    readonly StripeClient client;
    readonly string signingSecret;
    const string Provider = "stripe-test";

    public StripeGateway(string testKey, string signingSecret, Stripe.IHttpClient? transport = null)
    {
        if (!testKey.StartsWith("sk_test_", StringComparison.Ordinal) || !signingSecret.StartsWith("whsec_", StringComparison.Ordinal))
            throw new ArgumentException("Use Stripe test credentials.");
        client = new StripeClient(testKey, httpClient: transport);
        this.signingSecret = signingSecret;
    }

    public Task<Stripe.Checkout.Session> Checkout(string customer, string price, int quantity, Uri success, Uri cancel,
        string key, CancellationToken token = default)
    {
        if (!customer.StartsWith("cus_", StringComparison.Ordinal) || !price.StartsWith("price_", StringComparison.Ordinal) ||
            quantity is < 1 or > 100 || success.Scheme != "https" || cancel.Scheme != "https" || string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("Invalid checkout configuration.");
        return new SessionService(client).CreateAsync(new SessionCreateOptions
        {
            Customer = customer, Mode = "subscription", SuccessUrl = success.AbsoluteUri, CancelUrl = cancel.AbsoluteUri,
            LineItems = [new SessionLineItemOptions { Price = price, Quantity = quantity }]
        }, new RequestOptions { IdempotencyKey = key }, token);
    }

    async Task<Subscription> Load(string customer, string subscription, CancellationToken token)
    {
        var current = await new SubscriptionService(client).GetAsync(subscription, new() { Expand = ["latest_invoice"] }, cancellationToken: token);
        if (current.Livemode || current.CustomerId != customer || current.Id != subscription) throw new AuthorizationException();
        return current;
    }

    public async Task<Refund> RefundPayment(string customer, string paymentIntent, long amount, string key,
        CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (!customer.StartsWith("cus_", StringComparison.Ordinal) || !paymentIntent.StartsWith("pi_", StringComparison.Ordinal) || amount <= 0)
            throw new ArgumentException("Invalid refund.");
        var payment = await new PaymentIntentService(client).GetAsync(paymentIntent, cancellationToken: token);
        if (payment.Livemode || payment.CustomerId != customer || payment.Id != paymentIntent)
            throw new AuthorizationException();
        if (payment.Status != "succeeded" || payment.AmountReceived < amount)
            throw new ArgumentException("Payment is not eligible for this refund.");
        return await new RefundService(client).CreateAsync(new RefundCreateOptions
        {
            PaymentIntent = paymentIntent, Amount = amount
        }, new RequestOptions { IdempotencyKey = key }, token);
    }

    public async Task ChangePrice(string customer, string subscription, string item, string price,
        bool prorate, string key, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (!price.StartsWith("price_", StringComparison.Ordinal)) throw new ArgumentException("Invalid price.");
        var current = await Load(customer, subscription, token);
        var line = current.Items?.Data?.SingleOrDefault(x => x.Id == item) ?? throw new AuthorizationException();
        await new SubscriptionService(client).UpdateAsync(subscription, new SubscriptionUpdateOptions
        {
            Items = [new SubscriptionItemOptions { Id = item, Price = price, Quantity = line.Quantity }],
            ProrationBehavior = prorate ? "create_prorations" : "none"
        }, new RequestOptions { IdempotencyKey = key }, token);
    }

    public async Task CancelAtPeriodEnd(string customer, string subscription, string key, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        await Load(customer, subscription, token);
        await new SubscriptionService(client).UpdateAsync(subscription, new() { CancelAtPeriodEnd = true },
            new() { IdempotencyKey = key }, token);
    }

    public async Task<Payment> Snapshot(string customer, string subscription, CancellationToken token = default)
    {
        var sequence = DateTimeOffset.UtcNow.UtcTicks;
        var current = await Load(customer, subscription, token);
        var invoice = current.LatestInvoice ?? throw new InvalidDataException("Expected an expanded Stripe invoice.");
        var status = current.Status switch
        {
            "active" when invoice.Status == "paid" => "paid",
            "canceled" or "incomplete_expired" => "cancelled",
            "unpaid" or "past_due" => "failed",
            _ => "pending"
        };
        return new(customer, invoice.Id, invoice.AmountPaid, sequence, status) { Subscription = subscription };
    }

    public async Task Reconcile(string customer, string subscription, CancellationToken token = default) =>
        await Accounts.Reconcile(await Snapshot(customer, subscription, token));

    static Billing Accounts => new(Provider, (_, _) => null);
    public Task<bool> Active(string customer, string subscription) => Accounts.Active(customer, subscription);
    public Task<bool> Active(string customer) => Accounts.Active(customer);

    public async Task<bool> Receive(byte[] raw, string signature, Func<string, string, Task<bool>> linked, CancellationToken token = default)
    {
        var message = EventUtility.ConstructEvent(Encoding.UTF8.GetString(raw), signature, signingSecret);
        if (message.Livemode) throw new AuthorizationException();
        var pair = message.Data.Object switch
        {
            Subscription s => (s.CustomerId, s.Id),
            Invoice i => (i.CustomerId, i.Parent?.SubscriptionDetails?.SubscriptionId),
            Stripe.Checkout.Session s => (s.CustomerId, s.SubscriptionId),
            _ => (null, null)
        };
        if (pair.Item1 is not { } customer || pair.Item2 is not { } subscription) return false;
        if (!await linked(customer, subscription)) throw new AuthorizationException();
        // Refresh authoritative state instead of trusting a delayed event's status.
        var snapshot = await Snapshot(customer, subscription, token);
        return await new Inbox<Payment>(Provider, (_, _) => new(message.Id, snapshot)).Receive(raw, signature, Accounts.Reconcile);
    }
}
