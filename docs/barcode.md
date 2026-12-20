# QR codes and EAN-13

Render a QR image for an invoice identifier and obtain the bar pattern for a product label. Choose the output according to the renderer that consumes it.

[DotBlaze.Barcode](../src/DotBlaze.Barcode) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.Barcode
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Barcode/DotBlaze.Barcode.csproj
```

Use a string for the EAN so leading zeroes survive import. Supply all thirteen digits including the check digit. The QR encoder is included through the package dependency.

<a name="usage"></a>

## Integration steps

1. Validate the product code at import time. The checksum weights alternating digits by 1 and 3. The weighted total including the check digit must be divisible by ten.
2. Render the 95 returned modules left to right. Draw a black bar for `1` and a white space for `0` at the same width, with clear quiet zones on both sides.
3. Return `QrPng` bytes as `image/png` or store them as binary. Pixels controls module size from 1 through 20. Use an opaque lookup token if the label is public.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/BarcodeGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. This example uses the test project for assertions and needs no running web server.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Barcode;

namespace SampleApp.Tests;

public sealed class BarcodeGuideTest
{
    [Fact]
    public void Exercise()
    {
        var modules = Codes.Ean13Modules("4006381333931");
        Assert.Equal(95, modules.Length);
        Assert.StartsWith("101", modules);
        Assert.EndsWith("101", modules);
        Assert.Throws<ArgumentException>(() => Codes.Ean13Modules("4006381333930"));
        var png = Codes.QrPng("INV-42", pixels: 6);
        Assert.Equal(new byte[] { 137, 80, 78, 71 }, png[..4]);
        Assert.Throws<ArgumentOutOfRangeException>(() => Codes.QrPng("INV-42", 0));
    }
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~BarcodeGuideTest
```

The valid EAN produces a 95-character pattern and the one-digit change is rejected. The first four QR bytes match the PNG signature. Verify scanning on a printed sample before deployment.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Barcode`. The linked declarations include implementation details and any additional members.

<a name="api-codes"></a>

### [`Codes`](../src/DotBlaze.Barcode/Barcode.cs)

```text
string Ean13Modules(string digits)
byte[] QrPng(string text, int pixels = 6)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Blank or invalid QR input.** Reject whitespace and keep the payload short enough for the encoder. A QR code exposes the encoded text to anyone who scans it.
- **Scanner misses the label.** Use integer module widths, preserve margins and avoid smoothing during resizing. Test the final print scale.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/BusinessTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~BusinessTest.Currency_tax
```

[Images](images.md) · [Invoice totals and numbering](invoice.md)
