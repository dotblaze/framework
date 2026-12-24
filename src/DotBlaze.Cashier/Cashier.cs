using DotBlaze.Webhook;

[assembly: DotBlaze.DotBlazePackage]
namespace DotBlaze.Cashier;

[Migration("2026_12_22_000005_billing")]
public sealed class BillingMigration : Migration
{
    public override void Up() => Schema.Create("billing_accounts", t =>
    {
        t.Id(); t.String("provider", 64); t.String("customer", 128); t.String("invoice"); t.String("status");
        t.BigInteger("amount"); t.BigInteger("sequence"); t.Unique("provider", "customer");
    });
    public override void Down() => Schema.DropIfExists("billing_accounts");
}

[Migration("2026_12_24_000001_billing_subscriptions")]
public sealed class SubscriptionMigration : Migration
{
    public override void Up() => Schema.Create("billing_subscriptions", t =>
    {
        t.Id(); t.String("provider", 64); t.String("customer", 128); t.String("subscription", 128);
        t.String("invoice"); t.String("status"); t.BigInteger("amount"); t.BigInteger("sequence");
        t.Unique("provider", "customer", "subscription");
    });
    public override void Down() => Schema.DropIfExists("billing_subscriptions");
}

public sealed record Payment(string Customer, string Invoice, long Amount, long Sequence, string Status)
{
    public string? Subscription { get; init; }
}
public sealed class Billing(string provider, Func<byte[], string, Verified<Payment>?> verify)
{
    TableQuery Account(string customer) => DB.Table("billing_accounts").Where("provider", provider).Where("customer", customer);
    public Task<bool> Receive(byte[] raw, string signature) => new Inbox<Payment>(provider, verify).Receive(raw, signature, Reconcile);
    TableQuery Subscriptions(string customer) => DB.Table("billing_subscriptions").Where("provider", provider).Where("customer", customer);
    public Task<bool> Active(string customer, string subscription) =>
        Subscriptions(customer).Where("subscription", subscription).Where("status", "paid").Exists();
    public async Task<bool> Active(string customer) =>
        await Subscriptions(customer).Where("status", "paid").Exists() ||
        (!await Subscriptions(customer).Exists() && await Account(customer).Where("status", "paid").Exists());

    internal async Task<long> SubscriptionSequence(string customer, string subscription) =>
        Convert.ToInt64(await Subscriptions(customer).Where("subscription", subscription).Value("sequence"));

    public Task Reconcile(Payment snapshot) => Apply(snapshot, null);
    internal Task ApplyRefresh(Payment snapshot) => Apply(snapshot, snapshot.Sequence - 1);

    // Read before the network call. A competing commit invalidates the response and
    // the inbox receipt together, so retry with a fresh provider read.
    internal async Task<bool> Refresh(string customer, string subscription, Func<long, Task<Payment>> fetch, Func<Payment, Task<bool>> commit, CancellationToken token)
    {
        for (var attempt = 1; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            var previous = await SubscriptionSequence(customer, subscription);
            var payment = await fetch(checked(previous + 1));
            try { return await commit(payment); }
            catch (System.Data.DBConcurrencyException) when (attempt < 3 && DB.Connection().Context.Database.CurrentTransaction == null)
            {
                // The failed transaction has rolled back. Never retry inside a caller's transaction.
            }
            catch (System.Data.Common.DbException) when (previous == 0 && attempt < 3 && DB.Connection().Context.Database.CurrentTransaction == null)
            {
                // Two first-time refreshes can race on the unique subscription key.
                if (await SubscriptionSequence(customer, subscription) == 0) throw;
            }
        }
    }

    Task Apply(Payment snapshot, long? expected) => DB.Transaction(async () =>
    {
        if (string.IsNullOrWhiteSpace(snapshot.Customer) || snapshot.Customer.Length > 128 ||
            string.IsNullOrWhiteSpace(snapshot.Invoice) || snapshot.Invoice.Length > 255 ||
            snapshot.Subscription is { Length: > 128 } || snapshot.Amount < 0 || snapshot.Sequence <= 0 ||
            snapshot.Status is not ("paid" or "failed" or "cancelled" or "pending"))
            throw new ArgumentException("Invalid provider snapshot.");
        if (snapshot.Subscription is { } subscription)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(subscription);
            TableQuery Row() => Subscriptions(snapshot.Customer).Where("subscription", subscription);
            var valuesToUpdate = new
            {
                invoice = snapshot.Invoice, amount = snapshot.Amount, sequence = snapshot.Sequence, status = snapshot.Status
            };
            if (expected is > 0)
            {
                if (await Row().Where("sequence", expected.Value).Update(valuesToUpdate) != 1)
                    throw new System.Data.DBConcurrencyException("Subscription changed during refresh.");
            }
            else if (!await Row().Exists()) await DB.Table("billing_subscriptions").Insert(new
            {
                provider, customer = snapshot.Customer, subscription, invoice = snapshot.Invoice,
                amount = snapshot.Amount, sequence = snapshot.Sequence, status = snapshot.Status
            });
            else if (expected == 0) throw new System.Data.DBConcurrencyException("Subscription created during refresh.");
            else await Row().Where("sequence", "<", snapshot.Sequence).Update(valuesToUpdate);
            return;
        }
        var values = new { provider, customer = snapshot.Customer, invoice = snapshot.Invoice, amount = snapshot.Amount,
            sequence = snapshot.Sequence, status = snapshot.Status };
        if (!await Account(snapshot.Customer).Exists()) await DB.Table("billing_accounts").Insert(values);
        else await Account(snapshot.Customer).Where("sequence", "<", snapshot.Sequence).Update(values);
    });
}
