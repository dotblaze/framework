using System.Collections.Concurrent;
using DotBlaze.Webhook;

namespace DotBlaze.Cashier;

/// <summary>Local test provider. This never takes payment data or contacts a processor.</summary>
public sealed class Sandbox
{
    readonly ConcurrentDictionary<string, Payment> invoices = new();
    readonly ConcurrentDictionary<string, Payment> events = new();
    public Billing Billing => new("local-sandbox", (payload, receipt) =>
        events.TryGetValue(receipt, out var payment) && payload.AsSpan().SequenceEqual(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(payment))
            ? new Verified<Payment>(receipt, payment) : null);

    public Payment Checkout(string customer, long amount) => amount > 0
        ? invoices.GetOrAdd(customer, key => new(key, Guid.NewGuid().ToString("N"), amount, 1, "pending"))
        : throw new ArgumentOutOfRangeException(nameof(amount));

    public (byte[] Payload, string Receipt) Transition(string customer, string state, bool renewal = false)
    {
        if (state is not ("paid" or "failed" or "cancelled")) throw new ArgumentException("Invalid payment state.");
        var current = invoices[customer];
        if (current.Status == "cancelled") throw new InvalidOperationException("Subscription cancelled.");
        var next = current with { Status = state, Sequence = current.Sequence + 1,
            Invoice = renewal ? Guid.NewGuid().ToString("N") : current.Invoice };
        if (!invoices.TryUpdate(customer, next, current)) throw new InvalidOperationException("Stale invoice.");
        var receipt = Guid.NewGuid().ToString("N");
        events[receipt] = next;
        return (System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(next), receipt);
    }
    public Task Reconcile(string customer) => Billing.Reconcile(invoices[customer]);
}
