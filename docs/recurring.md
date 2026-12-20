# Recurring schedules

Compute due dates from a fixed calendar anchor. Use the same rule when replaying missed months and when previewing the next bill.

[DotBlaze.Recurring](../src/DotBlaze.Recurring) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.Recurring
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Recurring/DotBlaze.Recurring.csproj
```

The calculator requires no migration. Persist the original `DateOnly`, period, positive interval and next zero-based index in the host. Choose the business timezone before converting a clock reading to a date.

<a name="usage"></a>

## Integration steps

1. Choose `Day`, `Week`, `Month` or `Year`. Occurrence zero always uses the start date. Each later offset is the interval multiplied by the index.
2. Pass the original anchor for every calculation. February clamps to the last available day. March returns to day 31.
3. For scheduled posting, process only due occurrences. Save the ledger entry and advance the cursor in one transaction. See [MonthlyLedger](../samples/SampleApp/app/Editorial/MonthlyLedger.cs) for a bounded catch-up loop and [scheduler setup](scheduling.md).

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/RecurringGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. This example uses the test project for assertions and needs no running web server.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Recurring;

namespace SampleApp.Tests;

public sealed class RecurringGuideTest
{
    [Fact]
    public void Exercise()
    {
        var billing = new Recurrence(new(2024, 1, 31), Period.Month);
        Assert.Equal(new DateOnly(2024, 1, 31), billing.Occurrence(0));
        Assert.Equal(new DateOnly(2024, 2, 29), billing.Occurrence(1));
        Assert.Equal(new DateOnly(2024, 3, 31), billing.Occurrence(2));
        var fortnight = new Recurrence(new(2024, 1, 1), Period.Week, 2);
        Assert.Equal(new DateOnly(2024, 1, 29), fortnight.Occurrence(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => billing.Occurrence(-1));
    }
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~RecurringGuideTest
```

The leap-year schedule yields January 31, February 29 and March 31. Two fortnightly intervals cover 28 days. Negative indexes fail.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Recurring`. The linked declarations include implementation details and any additional members.

<a name="api-recurrence"></a>

### [`Recurrence`](../src/DotBlaze.Recurring/Recurring.cs)

```text
Recurrence(DateOnly Start, Period Period, int Interval = 1)
DateOnly Occurrence(int index)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Dates drift after February.** Check that persisted state contains the original January date. Reusing the previous output as the anchor accumulates drift.
- **Duplicate charge on replay.** The calculator has no memory of execution. Enforce a unique series and occurrence in your ledger. Keep payment requests separately idempotent.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/BusinessTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~BusinessTest.Geocoder_and_monthly
```

[Invoice totals and numbering](invoice.md) · [Typed settings and revisions](settings.md)
