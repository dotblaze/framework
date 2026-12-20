# Page metadata and structured data

Build a canonical head block with an encoded title and article metadata. Verify the output without starting a browser.

[DotBlaze.SEO](../src/DotBlaze.SEO) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.SEO
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.SEO/DotBlaze.SEO.csproj
```

Register the tag helpers for DotBlaze.SEO in the view imports when using `dbz-seo`. Alternatively call `Metadata.Head` in a Blade layout. Use one rendering path per page to prevent duplicate titles.

<a name="usage"></a>

## Integration steps

1. Set site-level title and description defaults. Build the canonical URL from a configured public origin and the record route.
2. Pass `PageKind.Article` for article markup. Supply the raw page title once. The helper encodes it while creating HTML and structured metadata.
3. Place the generated block in the document head. Compare the canonical URL with the public sitemap entry. Serve private pages through normal authorization even when excluded from discovery.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/SEOGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. This example uses the test project for assertions and needs no running web server.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.SEO;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace SampleApp.Tests;

public sealed class SEOGuideTest
{
    [Fact]
    public void Exercise()
    {
        var helper = new SeoTagHelper
        {
            Metadata = new Metadata("Site", "Description"),
            Canonical = new Uri("https://example.test/post"),
            Kind = PageKind.Article,
            PageTitle = "<Post>"
        };
        var output = new TagHelperOutput("dbz-seo", new(), (_, _) => throw new InvalidOperationException());
        helper.Process(new TagHelperContext(new(), new Dictionary<object, object>(), "seo"), output);
        Assert.Null(output.TagName);
        var html = output.Content.GetContent();
        Assert.Contains("<title>&lt;Post&gt;</title>", html);
        Assert.Contains("\"@type\":\"Article\"", html);
    }
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~SEOGuideTest
```

The tag helper removes the wrapper. The browser title escapes angle brackets while the structured data declares an Article.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.SEO`. The linked declarations include implementation details and any additional members.

<a name="api-metadata"></a>

### [`Metadata`](../src/DotBlaze.SEO/SEO.cs)

```text
Metadata(string Site, string Description)
HtmlString Head(Uri canonical, string? title = null, string? description = null, PageKind kind = PageKind.WebPage)
```

<a name="api-seotaghelper"></a>

### [`SeoTagHelper`](../src/DotBlaze.SEO/SeoTagHelper.cs)

```text
void Process(TagHelperContext context, TagHelperOutput output)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Double-encoded title.** Pass plain text to the metadata object. Do not HTML-encode it a second time in the layout.
- **Literal dbz-seo tag.** Check the tag helper assembly import and both required attributes, metadata and canonical.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/BackendTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~BackendTest.Article_tag
```

[Publishing a sitemap](sitemap.md) · [Blade](blade.md) · [Views](views.md)
