# Text and HTML to PDF

Create a small text receipt in process or render a trusted Blade invoice using Chromium. The two paths have different font and deployment requirements.

[DotBlaze.Pdf](../src/DotBlaze.Pdf) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.Pdf
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Pdf/DotBlaze.Pdf.csproj
```

`TextPdf` runs in process. For `HtmlPdf` install Node, Playwright and Chromium in the renderer directory. In this checkout run `npm install` and `npx playwright install chromium` inside `tests/Browser`. Set `DBZ_PLAYWRIGHT_DIR` to its absolute path for the linked HTML test.

<a name="usage"></a>

## Integration steps

1. Pass one Latin-1 line per element. Use decimal formatting appropriate to the invoice. Text output wraps long lines and creates additional pages as needed.
2. For styled layouts construct `HtmlPdf` with the Playwright working directory and `PageOptions`. Use `View` with a registered view renderer or `Render` with trusted self-contained HTML. Embed essential assets.
3. Return the bytes with media type `application/pdf`. Honor cancellation and discard incomplete output. Run the optional invoice test to check multiple pages and blocked external requests.

Use `TextPdf.SupportsLine` to check each label before rendering. For Unicode reports, [Renderer.ExportPdfAsync](report.md#api-renderer) accepts an `HtmlPdf` instance. Install fonts that cover the expected characters on every rendering host. A pre-cancelled render exits before starting Node.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/PdfGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. This example uses the test project for assertions and needs no running web server.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Pdf;
using System.Text;

namespace SampleApp.Tests;

public sealed class PdfGuideTest
{
    [Fact]
    public void Exercise()
    {
        var bytes = TextPdf.Render(["Order 42", "Books", "USD 22.02"]);
        var pdf = Encoding.Latin1.GetString(bytes);
        Assert.StartsWith("%PDF-1.4", pdf);
        Assert.EndsWith("%%EOF\n", pdf);
        Assert.Throws<ArgumentException>(() => TextPdf.Render(["first\nsecond"]));
        Assert.Throws<OperationCanceledException>(() => TextPdf.Render(["order"], token: new(true)));
    }
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~PdfGuideTest
```

The text renderer produces a PDF header and end marker. It rejects an embedded newline. The example requires no browser. The linked integration test requires the Playwright directory to exercise HTML rendering.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Pdf`. The linked declarations include implementation details and any additional members.

<a name="api-pageoptions"></a>

### [`PageOptions`](../src/DotBlaze.Pdf/HtmlPdf.cs)

```text
PageOptions(string Format = "A4", int MarginMm = 0, bool Landscape = false, string Font = "sans-serif")
```

<a name="api-htmlpdf"></a>

### [`HtmlPdf`](../src/DotBlaze.Pdf/HtmlPdf.cs)

```text
HtmlPdf(string workingDirectory, PageOptions? options = null)
Task<byte[]> View(IViewRenderer views, string name, object model, CancellationToken token = default)
Task<byte[]> Render(string html, CancellationToken token = default)
```

<a name="api-textpdf"></a>

### [`TextPdf`](../src/DotBlaze.Pdf/Pdf.cs)

```text
bool SupportsLine(string line)
byte[] Render(IEnumerable<string> lines, int width = 595, int height = 842, int margin = 36, CancellationToken token = default)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Unsupported text.** Split control characters into separate lines. For scripts outside Latin-1 use the HTML renderer with installed fonts.
- **Missing images or timeout.** The browser runs offline with scripts disabled. Embed assets, verify the working directory and check the input size and 30-second rendering deadline.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/ReleaseTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~ReleaseTest.Invoice_has
```

[Invoice totals and numbering](invoice.md) · [Grouped reports and exports](report.md) · [Views](views.md)
