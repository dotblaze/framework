# Money and currency conversion

Price two units in USD and quote the order in whole rupiah. Use `Amount` at the point where a raw decimal acquires a currency and a rounding rule.

[DotBlaze.Money](../src/DotBlaze.Money) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.Money
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Money/DotBlaze.Money.csproj
```

No storage or exchange-rate service is required. Keep value, currency and precision together when saving a price. Accept the rate from a trusted quote at a known time.

<a name="usage"></a>

## Integration steps

1. Construct the unit price with a decimal literal. The constructor rounds ties away from zero, so the stored unit is 10.01.
2. Call `Scale` on the rounded unit. Multiplying the original decimal first would produce 20.01 and a different invoice.
3. Supply target units per source unit. The exchange multiplies by the positive rate and rounds to the target precision. Store the quote and rate with the order if you must reproduce it.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/MoneyGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. This example uses the test project for assertions and needs no running web server.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Money;

namespace SampleApp.Tests;

public sealed class MoneyGuideTest
{
    [Fact]
    public void Exercise()
    {
        var unit = new Amount(10.005m, "USD");
        Assert.Equal(10.01m, unit.Value);
        var pair = unit.Scale(2);
        Assert.Equal(20.02m, pair.Value);
        var quote = pair.Exchange("IDR", 15000m, 0);
        Assert.Equal(300300m, quote.Value);
        Assert.Throws<ArgumentException>(() => { _ = pair + quote; });
        Assert.Throws<ArgumentOutOfRangeException>(() => pair.Exchange("IDR", 0));
    }
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~MoneyGuideTest
```

Two units cost USD 20.02. At the sample rate the quote is IDR 300300. Both invalid operations raise exceptions before producing an amount.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Money`. The linked declarations include implementation details and any additional members.

<a name="api-amount"></a>

### [`Amount`](../src/DotBlaze.Money/Money.cs)

```text
Amount(decimal value, string currency, int precision = 2)
Amount Scale(decimal factor)
Amount Exchange(string target, decimal rate, int precision = 2)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Currency mismatch.** Addition requires both currency and precision to agree. Convert explicitly under the pricing policy before adding.
- **Rejected currency.** Supply exactly three uppercase ASCII letters and 0–6 decimal places. The constructor checks syntax. Validate your supported currencies separately.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/BusinessTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~BusinessTest.Currency_tax
```

[Invoice totals and numbering](invoice.md)
