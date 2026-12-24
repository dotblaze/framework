# Subscription billing and reconciliation

Exercise subscription activation, failed renewals and duplicate payment events without contacting a payment provider.

[DotBlaze.Cashier](../src/DotBlaze.Cashier) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Stripe modes and rollout](#stripe-modes)
- [Paddle](#paddle)
- [Complete example](#complete-example)
- [API reference](#api)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

Target .NET 10 and use the same DotBlaze 1.5.x version for all first-party packages. In an application that does not yet reference this package, run the following from its project directory.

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

<a name="stripe-modes"></a>

## Stripe modes and rollout

Use `StripeGateway.Reconcile` and `Receive` to update entitlements. Both read the stored subscription revision before fetching Stripe state. Each successful refresh increments that revision, including when upgrading a row that used clock ticks. No schema migration is required. Upgrade all workers together. The read-only `Snapshot` method still returns an observation timestamp in `Sequence`. Do not pass that timestamp to `Billing.Reconcile` to order Stripe writes.

If another worker updates the subscription during the request, the gateway rolls back the conflicting write and its webhook receipt, then fetches current state again. It makes up to three attempts. On continued contention, retry the operation later. Call the gateway outside a database transaction so it can roll back independently. If the caller owns the transaction, propagate the conflict, roll back and retry the entire operation.

The constructor accepts test keys only. Live operations require an explicit call to `StripeGateway.Live`. Keep this choice in trusted server configuration. Resolve the credentials from the host's secret store. Never send them to a browser, log them or select them using request parameters.

```csharp
var gateway = new StripeGateway(testKey, testEndpointSecret);
// In a separately configured live deployment only
var production = StripeGateway.Live(liveKey, liveEndpointSecret);
```

1. Choose a [Stripe server key](https://docs.stripe.com/keys) scoped to the required operations. Use `sk_test_` or `rk_test_` for test deployments and `sk_live_` or `rk_live_` for live deployments. Each webhook endpoint has its own signing secret. The `whsec_` prefix alone cannot establish the endpoint's mode.
2. Apply the billing and webhook migrations. Existing `stripe-test` records keep their provider name. The live gateway uses `stripe-live` for entitlements and processed webhook IDs. Never copy test entitlements into live tables. The gateway assumes one Stripe account per mode per database.
3. Authorize the tenant and resolve the customer, subscription, price, quantity and HTTPS return URLs on the server. Store the intended product, currency and amount separately. Use a new [idempotency key](https://docs.stripe.com/api/idempotent_requests) per operation and persist it for retries. Cashier accepts 1 to 255 printable ASCII characters with no leading or trailing whitespace.
4. Pass the unmodified request body and Stripe signature to `Receive`. The `linked` callback must verify the customer and subscription against the intended account. The gateway verifies the [Stripe event](https://docs.stripe.com/webhooks), checks the mode, then reads current subscription and invoice state. A duplicate or unrelated event returns `false`. A failed transaction leaves the receipt retryable. Keep fulfillment independently idempotent.
5. Reconcile existing subscriptions before granting access. Use `Active(customer, subscription)` for product-specific checks. The checkout redirect alone grants no entitlement. Confirm refund status separately before recording a completed refund. If a write response fails validation or times out, reconcile with Stripe before retrying with the original key.
6. Exercise [the hosted test-mode checks](integration-checks.md#providers) and verify signed delivery, failed renewals and cancellation in a sandbox. Before switching traffic, verify production credentials, endpoint configuration and monitoring. To suspend new billing, stop issuing mutations and keep receiving verified events for reconciliation. Switching to test mode does not undo live operations.

<a name="paddle"></a>

## Paddle

`PaddleGateway` works with Paddle Billing and keeps the same records as the Stripe gateway. Paddle is the merchant of record: it collects the sales tax.

```csharp
var gateway = new PaddleGateway(sandboxKey, notificationSecret);
// In a separately configured live deployment only
var production = PaddleGateway.Live(liveKey, notificationSecret);
```

Create a customer and send them to the checkout. Set a default payment link in Paddle first; the checkout URL opens there.

```csharp
var customer = await gateway.Customer(user.Email, user.Name);   // finds an existing one too: store the ctm_ id
var checkout = await gateway.Checkout(customer, "pri_monthly", customData: new { user = user.Id });
return Redirect(checkout.Url!.ToString());
```

Subscribe a notification destination to `subscription.*` and `transaction.*`, and pass its requests on. Exclude the route from [CSRF protection](csrf.md).

```csharp
await gateway.Receive(body, Request.Headers["Paddle-Signature"].ToString(),
    async (customer, subscription) => await Team.Where(t => t.PaddleId == customer).Exists());
```

The gateway checks the signature and its age (five minutes), then reads the current subscription from Paddle, so late and repeated events do no harm. `linked` must check that the customer is one of yours. Afterwards `gateway.Active(customer)` answers from your database.

```csharp
await gateway.ChangePrice(customer, subscription, from: "pri_monthly", to: "pri_yearly", prorate: true);
await gateway.ChangeQuantity(customer, subscription, "pri_seat", 5, prorate: false);
await gateway.CancelAtPeriodEnd(customer, subscription);
await gateway.KeepSubscription(customer, subscription);   // take the cancellation back
await gateway.PauseAtPeriodEnd(customer, subscription);
var portal = await gateway.Portal(customer, subscription);   // change the payment method, see invoices
var refund = await gateway.RefundPayment(customer, "txn_...", "Ordered twice");
```

- `Active` is true for the Paddle status `active` only. A trial is recorded as `pending`; past due and paused subscriptions as `failed`.
- Paddle has no idempotency keys. After a timeout, look at the state in Paddle before you repeat a checkout or refund.
- Paddle approves most refunds later. Listen for `adjustment.updated` to learn the result; `Receive` returns `false` for it.
- In tests, `Http.Fake()` stands in for Paddle.

The gateway is tested against recorded response shapes, not against Paddle's own servers. Run a purchase, a renewal, and a cancellation in the [Paddle sandbox](https://developer.paddle.com/build/tools/sandbox) before going live.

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
static StripeGateway Live(string liveKey, string signingSecret, Stripe.IHttpClient? transport = null)
bool IsLive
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

<a name="api-paddlegateway"></a>

### [`PaddleGateway`](../src/DotBlaze.Cashier/PaddleGateway.cs)

```text
PaddleGateway(string sandboxKey, string signingSecret)
static PaddleGateway Live(string liveKey, string signingSecret)
bool IsLive
Task<string> Customer(string email, string? name = null)
Task<PaddleCheckout> Checkout(string customer, string price, int quantity = 1, object? customData = null)
Task<Uri> Portal(string customer, params string[] subscriptions)
Task<string> RefundPayment(string customer, string transaction, string reason, long? amount = null, string? item = null)
Task ChangePrice(string customer, string subscription, string from, string to, bool prorate)
Task ChangeQuantity(string customer, string subscription, string price, int quantity, bool prorate)
Task CancelAtPeriodEnd(string customer, string subscription)
Task CancelNow(string customer, string subscription)
Task PauseAtPeriodEnd(string customer, string subscription)
Task Resume(string customer, string subscription)
Task KeepSubscription(string customer, string subscription)
Task<Payment> Snapshot(string customer, string subscription)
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
dotnet test tests/SampleApp.Tests --filter "FullyQualifiedName~OperationsTest.Billing_rejects|FullyQualifiedName~ReleaseTest.Stripe_|FullyQualifiedName~ReleaseTest.Failed_billing|FullyQualifiedName~ReleaseTest.Provider_reconciles"
```

[Webhook outbox and retries](webhooks.md) · [Invoice totals and numbering](invoice.md)
