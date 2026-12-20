# Subscription billing and reconciliation

Exercise subscription activation, failed renewals and duplicate payment events without contacting a payment provider.

[DotBlaze.Cashier](../src/DotBlaze.Cashier) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [API reference](#api)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

This package is a [local preview](package-directory.md#local-previews). Use a feed containing matching builds. Target .NET 10 and the DotBlaze 1.5.x line used in this checkout. In an application that does not yet reference this package, run the following from its project directory.

```shell
dotnet add package DotBlaze.Cashier
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Cashier/DotBlaze.Cashier.csproj
```

Direct project dependencies include [DotBlaze.Webhook](../src/DotBlaze.Webhook). Keep their versions aligned with the host.

Apply billing migrations. Use `Sandbox` locally. The second half of the test supplies a deliberately trivial verification callback. Never deploy that callback. Use the provider integration and separate test credentials for external testing.

For a new host, review the [migration setup](migrations.md) and run `dotblaze migrate` (SDK fallback `dotnet run -- migrate`) against a development database. The test host prepares its own schema.

<a name="usage"></a>

## Integration steps

1. Associate the checkout with a customer and invoice before accepting provider events. Keep the original amount and currency in the order record.
2. Verify the original payload and signature before mapping to a stable event ID and payment. Return the same event ID on retry so duplicate delivery cannot grant access twice.
3. Reconcile later provider state using its sequence. Check an individual subscription when the product entitlement belongs to one subscription. Review [StripeGateway](../src/DotBlaze.Cashier/StripeGateway.cs) and [provider tests](../tests/SampleApp.Tests/ReleaseTest.cs) before integrating a test account.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/CashierGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Cashier;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class CashierGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        var sandbox = new Sandbox();
        var first = sandbox.Checkout("test", 100);
        var initial = sandbox.Transition("test", "paid");
        Assert.True(await sandbox.Billing.Receive(initial.Payload, initial.Receipt));
        Assert.True(await sandbox.Billing.Active("test"));
        sandbox.Transition("test", "failed", renewal: true);
        await sandbox.Reconcile("test");
        Assert.False(await sandbox.Billing.Active("test"));
        Assert.NotEqual(first.Invoice, sandbox.Checkout("test", 100).Invoice);
        var payment = new Payment("customer", "invoice", 500, 2, "paid");
        var billing = new Billing("sandbox", (data, signature) => signature == "ok" ? new(data[0].ToString(), payment) : null);
        await Assert.ThrowsAsync<AuthorizationException>(() => billing.Receive([1], "bad"));
        Assert.True(await billing.Receive([1], "ok"));
        Assert.False(await billing.Receive([1], "ok"));
        Assert.True(await billing.Active("customer"));
        await billing.Reconcile(payment with { Sequence = 3, Status = "cancelled" });
        await billing.Receive([2], "ok");
        await billing.Reconcile(payment with { Customer = "multi", Subscription = "one" });
        await billing.Reconcile(payment with { Customer = "multi", Subscription = "two" });
        await billing.Reconcile(payment with { Customer = "multi", Subscription = "two", Status = "cancelled", Sequence = 3 });
        Assert.True(await billing.Active("multi"));
        Assert.True(await billing.Active("multi", "one"));
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~CashierGuideTest
```

The first sandbox payment enables access. Failed renewal disables it. Invalid verification fails, the repeated event returns false and cancellation of a separate subscription preserves the active one.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Cashier`. The linked declarations include implementation details and any additional members.

<a name="api-payment"></a>

### [`Payment`](../src/DotBlaze.Cashier/Cashier.cs)

```text
Payment(string Customer, string Invoice, long Amount, long Sequence, string Status)
```

<a name="api-billing"></a>

### [`Billing`](../src/DotBlaze.Cashier/Cashier.cs)

```text
Billing(string provider, Func<byte[], string, Verified<Payment>?> verify)
Task<bool> Receive(byte[] raw, string signature)
Task<bool> Active(string customer, string subscription)
Task<bool> Active(string customer)
Task Reconcile(Payment snapshot)
```

<a name="api-sandbox"></a>

### [`Sandbox`](../src/DotBlaze.Cashier/Sandbox.cs)

```text
Payment Checkout(string customer, long amount)
(byte[] Payload, string Receipt) Transition(string customer, string state, bool renewal = false)
Task Reconcile(string customer)
```

<a name="api-stripegateway"></a>

### [`StripeGateway`](../src/DotBlaze.Cashier/StripeGateway.cs)

```text
StripeGateway(string testKey, string signingSecret, Stripe.IHttpClient? transport = null)
Task<Stripe.Checkout.Session> Checkout(string customer, string price, int quantity, Uri success, Uri cancel, string key, CancellationToken token = default)
Task<Refund> RefundPayment(string customer, string paymentIntent, long amount, string key, CancellationToken token = default)
Task ChangePrice(string customer, string subscription, string item, string price, bool prorate, string key, CancellationToken token = default)
Task CancelAtPeriodEnd(string customer, string subscription, string key, CancellationToken token = default)
Task<Payment> Snapshot(string customer, string subscription, CancellationToken token = default)
Task Reconcile(string customer, string subscription, CancellationToken token = default)
Task<bool> Active(string customer, string subscription)
Task<bool> Active(string customer)
Task<bool> Receive(byte[] raw, string signature, Func<string, string, Task<bool>> linked, CancellationToken token = default)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Unexpected inactive account.** Check verified customer identity, subscription key, status and sequence. A checkout redirect alone is insufficient evidence.
- **Repeated delivery.** Acknowledge an already processed event without granting fulfillment again. Use a separate idempotent order transition for fulfillment.

<a name="verification"></a>

## Verification and related guides

To read an existing test subscription, follow the [Stripe test-mode check](integration-checks.md#providers).

Run the existing [regression test](../tests/SampleApp.Tests/OperationsTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~OperationsTest.Billing_rejects
```

[Webhook outbox and retries](webhooks.md) · [Invoice totals and numbering](invoice.md)
