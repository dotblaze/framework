# Invoice totals and numbering

Preview a two-book order and allocate its invoice number only when persistence succeeds. Calculation is pure. Issuing a number uses shared database state.

[DotBlaze.Invoice](../src/DotBlaze.Invoice) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.Invoice
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Invoice/DotBlaze.Invoice.csproj
```

Direct project dependencies include [DotBlaze.Money](../src/DotBlaze.Money), [DotBlaze.Settings](../src/DotBlaze.Settings). Keep their versions aligned with the host.

Apply the Settings migration for `NumberSeries`. Choose a stable scope such as the issuing company and a series key for the sequence. Your application owns the invoice rows and the unique constraint on scope, series and number.

For a new host, review the [migration setup](migrations.md) and run `dotblaze migrate` (SDK fallback `dotnet run -- migrate`) against a development database. The test host prepares its own schema.

<a name="usage"></a>

## Integration steps

1. Use `0.10m` for ten percent. The calculator rounds the quantity times the unit price, then scales that subtotal by the tax rate for each line.
2. Run `Calculate` as often as needed for a preview. On submission, reload authoritative item prices and tax rates and call `Issue` once.
3. Replace the successful assertion callback with your insert on the same connection. The counter update and callback share a transaction. Send email after commit. Persist a unique order identifier to handle repeated submissions.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/InvoiceGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Invoice;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class InvoiceGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        var series = new NumberSeries("shop-9", "retail");
        Line[] lines = [new("Book", new(10.005m, "USD"), 2, 0.10m)];
        var preview = Calculator.Calculate(lines);
        Assert.Equal(20.02m, preview.Net.Value);
        Assert.Equal(2m, preview.Tax.Value);
        Assert.Equal(22.02m, preview.Gross.Value);
        await Assert.ThrowsAsync<IOException>(() =>
            series.Issue(lines, (_, _) => throw new IOException()));
        await series.Issue(lines, (number, totals) =>
        {
            Assert.Equal(1L, number);
            Assert.Equal(preview, totals);
            return Task.CompletedTask;
        });
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~InvoiceGuideTest
```

The failed insert consumes no number. The successful callback receives number 1 and a gross of 22.02. This test exercises the counter without creating an application invoice row.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Invoice`. The linked declarations include implementation details and any additional members.

<a name="api-line"></a>

### [`Line`](../src/DotBlaze.Invoice/Invoice.cs)

```text
Line(string Label, Amount Price, decimal Quantity, decimal TaxRate)
```

<a name="api-totals"></a>

### [`Totals`](../src/DotBlaze.Invoice/Invoice.cs)

```text
Totals(Amount Net, Amount Tax, Amount Gross)
```

<a name="api-numberseries"></a>

### [`NumberSeries`](../src/DotBlaze.Invoice/Invoice.cs)

```text
NumberSeries(string scope, string series)
Task Issue(IEnumerable<Line> lines, Func<long, Totals, Task> persist)
```

<a name="api-calculator"></a>

### [`Calculator`](../src/DotBlaze.Invoice/Invoice.cs)

```text
Totals Calculate(IEnumerable<Line> lines)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Invalid invoice line.** Check for an empty label, nonpositive quantity, negative price or tax outside 0–1. Use one currency and precision per invoice.
- **StaleSettingException.** A competing issuer advanced the series. Reload the order, check if it was already issued, then retry the whole operation with a bounded retry policy.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/BusinessTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~BusinessTest.Scoped_history
```

[Money and currency conversion](money.md) · [Typed settings and revisions](settings.md) · [Text and HTML to PDF](pdf.md)
