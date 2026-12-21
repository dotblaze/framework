# Grouped reports and exports

Pivot authorized sales by category and branch. Produce identical subtotals in HTML, PDF and XLSX from the same cells.

[DotBlaze.Report](../src/DotBlaze.Report) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [API reference](#api)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

Target .NET 10 and use the same DotBlaze 1.5.x version for all first-party packages. In an application that does not yet reference this package, run the following from its project directory.

```shell
dotnet add package DotBlaze.Report
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Report/DotBlaze.Report.csproj
```

Direct project dependencies include [DotBlaze.Excel](../src/DotBlaze.Excel), [DotBlaze.Pdf](../src/DotBlaze.Pdf). Keep their versions aligned with the host.

Provide a query returning only rows visible to the current actor. Register named dimensions and a decimal measure. The fixture uses two tenants in memory. For saved reports and queue delivery use the Panel Operations integration.

<a name="usage"></a>

## Integration steps

1. Filter by tenant before exposing the data to the dataset. Map allowed dimension names to selectors. Treat saved group, filter and measure values as input to validate.
2. Pass the row definition and optional column name to `Pivot`. Sum rounds each value to two decimal places away from zero. Count contributes one per row.
3. Render the same cells for every format. Pass cancellation through aggregation and export. For large lists bound the source query as well as the output matrix.

The panel and exports use `PivotSummary`. Exports keep three fields (`Group`, `Column`, `Value`). With a named column, each group ends with a `Subtotal`, including groups with just one value. A `Column total` row follows for each distinct column. Missing cells contribute zero. A report with only an empty column label omits these extra rows. Every report ends with one `Total` row, including empty reports.

For single-line Latin-1 labels use `Renderer.Export(cells, "pdf")`. For Unicode labels pass a configured [HTML renderer](pdf.md) to `await Renderer.ExportPdfAsync(cells, new DotBlaze.Pdf.HtmlPdf(directory), token)`. Both HTML and Unicode PDF use the same escaped table.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/ReportGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. This example uses the test project for assertions and needs no running web server.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Report;
using DotBlaze.Excel;
using System.Text;
using System.Text.RegularExpressions;

namespace SampleApp.Tests;

public sealed class ReportGuideTest
{
    [Fact]
    public async Task Exercise()
    {
        (int Tenant, string Branch, decimal Price)[] sales = [(1, "A", 1.005m), (1, "B", 2m), (2, "B", 999m)];
        var dataset = new Dataset<(int Tenant, string Branch, decimal Price)>(() => Task.FromResult(sales.Where(s => s.Tenant == 1)),
            new() { ["category"] = _ => "book", ["branch"] = s => s.Branch }, s => s.Price);
        var cells = await dataset.Pivot(new("category"), "branch");
        foreach (var format in new[] { "html", "pdf", "xlsx" })
        {
            var bytes = Renderer.Export(cells, format).Content;
            var text = format == "xlsx" ? string.Join(" ", TabularFile.ReadXlsx(new MemoryStream(bytes)).Rows.SelectMany(r => r))
                : Encoding.UTF8.GetString(bytes);
            Assert.Contains("Subtotal", text);
            Assert.Equal(2, Regex.Matches(text, @"3\.01").Count);
            Assert.DoesNotContain("999.00", text);
            Assert.Throws<OperationCanceledException>(() => Renderer.Export(cells, format, new(true)));
        }
        var big = new Dataset<int>(() => Task.FromResult(Enumerable.Range(0, 10001)), new() { ["key"] = _ => "a" }, i => i);
        await Assert.ThrowsAsync<InvalidOperationException>(() => big.Pivot(new("key")));
        await Assert.ThrowsAsync<OperationCanceledException>(() => big.Pivot(new("key"), token: new(true)));
    }
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~ReportGuideTest
```

The value 1.005 rounds to 1.01 and the total is 3.01. The foreign tenant amount is absent. Subtotal and grand total both appear in each output. Excessive input and cancellation fail explicitly.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Report`. The linked declarations include implementation details and any additional members.

<a name="api-definition"></a>

### [`Definition`](../src/DotBlaze.Report/Report.cs)

```text
Definition(string Group, string? Filter = null, string Measure = "sum", int Version = 1)
```

<a name="api-cell"></a>

### [`Cell`](../src/DotBlaze.Report/Report.cs)

```text
Cell(string Row, string Column, decimal Value)
```

<a name="api-dataset-t"></a>

### [`Dataset<T>`](../src/DotBlaze.Report/Report.cs)

```text
Dataset<T>(IAsyncEnumerable<IEnumerable<T>> authorizedPages, Dictionary<string, Func<T, string?>> dimensions, Func<T, decimal> amount, int limit = 10000)
Dataset(Func<Task<IEnumerable<T>>> authorizedRows, Dictionary<string, Func<T, string?>> dimensions, Func<T, decimal> amount, int limit = 10000)
Task<Cell[]> Pivot(Definition definition, string? column = null, int maxCells = 1000, CancellationToken token = default)
```

### [`PivotSummary`](../src/DotBlaze.Report/Report.cs)

```text
PivotSummary(IEnumerable<Cell> cells, CancellationToken token = default)
IReadOnlyList<PivotRow> Rows
IReadOnlyDictionary<string, decimal> ColumnTotals
decimal GrandTotal
PivotRow(string Label, IReadOnlyDictionary<string, decimal> Values, decimal Total)
```

<a name="api-renderer"></a>

### [`Renderer`](../src/DotBlaze.Report/Report.cs)

```text
ExportFile Export(Cell[] cells, string format, CancellationToken token = default)
Task<ExportFile> ExportPdfAsync(Cell[] cells, HtmlPdf renderer, CancellationToken token = default)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Narrow the report.** Reduce source rows or filter by an allowed group. The default row limit is 10,000. Avoid unbounded materialization in the source callback.
- **Narrow the pivot.** Reduce the number of distinct dimensions. Check the product of row and column counts even for sparse matrices.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/OperationsTest.Acceptance.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter "FullyQualifiedName~OperationsTest.Sales_are|FullyQualifiedName~OperationsTest.Pivot_exports|FullyQualifiedName~ReportExportTest"
```

[CSV and XLSX exchange](excel.md) · [Text and HTML to PDF](pdf.md) · [Operations dashboard and report jobs](panel-operations.md)
