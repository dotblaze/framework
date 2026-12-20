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

public sealed record Payment(string Customer, string Invoice, long Amount, long Sequence, string Status);
public sealed class Billing(string provider, Func<byte[], string, Verified<Payment>?> verify)
{
    TableQuery Account(string customer) => DB.Table("billing_accounts").Where("provider", provider).Where("customer", customer);
    public Task<bool> Receive(byte[] raw, string signature) => new Inbox<Payment>(provider, verify).Receive(raw, signature, Reconcile);
    public Task<bool> Active(string customer) => Account(customer).Where("status", "paid").Exists();

    public Task Reconcile(Payment snapshot) => DB.Transaction(async () =>
    {
        if (snapshot.Amount < 0 || snapshot.Sequence <= 0 || snapshot.Status is not ("paid" or "failed" or "cancelled" or "pending"))
            throw new ArgumentException("Invalid provider snapshot.");
        var values = new { provider, customer = snapshot.Customer, invoice = snapshot.Invoice, amount = snapshot.Amount,
            sequence = snapshot.Sequence, status = snapshot.Status };
        if (!await Account(snapshot.Customer).Exists()) await DB.Table("billing_accounts").Insert(values);
        else await Account(snapshot.Customer).Where("sequence", "<", snapshot.Sequence).Update(values);
    });
}
