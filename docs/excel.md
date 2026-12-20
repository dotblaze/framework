# CSV and XLSX exchange

Export 10,001 records without building a second list of rows and read both CSV and XLSX into a bounded import.

[DotBlaze.Excel](../src/DotBlaze.Excel) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.Excel
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Excel/DotBlaze.Excel.csproj
```

Use `TabularFile` for server-side data exchange. No desktop Excel installation is needed. Choose row and upload byte limits before reading files. A memory stream keeps this test self-contained.

<a name="usage"></a>

## Integration steps

1. Choose an explicit header order and project only fields the current user may export. Use `Write` for a downloadable byte array or `WriteTo` for a supplied stream.
2. Reset the stream position before reading. Select `ReadCsv` or `ReadXlsx` based on the accepted format. The example raises the default row limit only for known test data.
3. Validate headers, types and permissions before saving. Enumerate `Import` results to execute the callback and capture row failures. Use stable business keys for retries. See [import retry tests](../tests/SampleApp.Tests/BackendTest.cs).

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/ExcelGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. This example uses the test project for assertions and needs no running web server.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Excel;

namespace SampleApp.Tests;

public sealed class ExcelGuideTest
{
    [Fact]
    public void Exercise()
    {
        foreach (var format in new[] { ExportFormat.Csv, ExportFormat.Xlsx })
        {
            using var stream = new MemoryStream();
            TabularFile.WriteTo(stream, ["value"], Enumerable.Range(1, 10001).Select(i => new[] { i.ToString() }), format);
            stream.Position = 0;
            var rows = format == ExportFormat.Csv ? TabularFile.ReadCsv(stream, 11000) : TabularFile.ReadXlsx(stream, 11000);
            Assert.Equal("10001", rows.Rows.Last()[0]);
            Assert.Throws<OperationCanceledException>(() => TabularFile.WriteTo(stream, ["value"], [], format, new(true)));
        }
    }
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~ExcelGuideTest
```

Both formats return 10001 as the last cell. A cancelled write throws. Column values are strings, so parse quantities under the intended culture before using them.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Excel`. The linked declarations include implementation details and any additional members.

<a name="api-importfailure"></a>

### [`ImportFailure`](../src/DotBlaze.Excel/Excel.cs)

```text
ImportFailure(int Row, string[] Values, string Error)
```

<a name="api-tabularfile"></a>

### [`TabularFile`](../src/DotBlaze.Excel/Excel.cs)

```text
IEnumerable<ImportFailure> Import(CsvData data, Func<IReadOnlyDictionary<string, string>, string?> save)
CsvData ReadXlsx(Stream stream, int maximumRows = 1000, int maximumBytes = 8 * 1024 * 1024)
```

<a name="api-exportfile"></a>

### [`ExportFile`](../src/DotBlaze.Excel/Export.cs)

```text
ExportFile(byte[] Content, string Name, string ContentType)
```

<a name="api-csvdata"></a>

### [`CsvData`](../src/DotBlaze.Excel/TabularFile.cs)

```text
CsvData(IReadOnlyList<string> Headers, IReadOnlyList<string[]> Rows)
```

<a name="api-tabularfile-tabularfile"></a>

### [`TabularFile`](../src/DotBlaze.Excel/TabularFile.cs) (TabularFile)

```text
CsvData ReadCsv(Stream stream, int maximumRows = 1000)
ExportFile Write(string name, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows, ExportFormat format)
void WriteTo(Stream output, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows, ExportFormat format, CancellationToken token = default)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Import limit reached.** Check row and byte limits separately. Avoid increasing the limits globally to accommodate one file.
- **Empty read after export.** Rewind seekable output or reopen the file. Keep the destination stream alive until writing is complete.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/BackendTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~BackendTest.Schemas_flags
```

[Grouped reports and exports](report.md) · [Queues](queues.md)
