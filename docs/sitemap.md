# Publishing a sitemap

Stream public page candidates into sitemap parts while keeping the previous index usable if a refresh fails.

[DotBlaze.Sitemap](../src/DotBlaze.Sitemap) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.Sitemap
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Sitemap/DotBlaze.Sitemap.csproj
```

Choose a public HTTPS origin and a writable output directory served under the corresponding URL. The generator treats the base path as a directory. Both `https://example.test/blog` and `https://example.test/blog/` place the part URLs under `/blog/` and exclude sibling paths such as `/blogger/` and `/store/`. The example creates a temporary directory and cleans up its own files.

<a name="usage"></a>

## Integration steps

1. Provide an asynchronous page sequence with explicit visibility and publication flags. Resolve URLs against the canonical origin. Filter unauthorized data at the source as well.
2. Generate parts in batches. The example uses one record per part to simplify verification. Read XML with an XML parser so escaped query delimiters round-trip correctly.
3. Schedule generation after publication. Check that each new part is served before retiring older files. Retry a failed refresh from a stable source snapshot.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/SitemapGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. This example uses the test project for assertions and needs no running web server.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Sitemap;
using System.Xml.Linq;

namespace SampleApp.Tests;

public sealed class SitemapGuideTest
{
    sealed class Scratch : IDisposable
    {
        readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("dbz-ops-");
        public string Path => directory.FullName;
        public void Dispose() => directory.Delete(true);
    }

    [Fact]
    public async Task Exercise()
    {
        var root = new Uri("https://example.test/");
        using var directory = new Scratch();
        async IAsyncEnumerable<Page> Pages()
        {
            await Task.Yield();
            yield return new(new(root, "one?a=b&c=d"), true, true);
            yield return new(new(root, "draft"), true, false);
            yield return new(new(root, "private"), false, true);
        }
        await Generator.Generate(directory.Path, root, Pages(), 1);
        var xml = XDocument.Load(Assert.Single(Directory.GetFiles(directory.Path, "pages-*.xml")));
        Assert.Equal("https://example.test/one?a=b&c=d", xml.Root!.Value);
        var index = Path.Combine(directory.Path, "sitemap.xml");
        var published = File.ReadAllBytes(index);
        async IAsyncEnumerable<Page> Interrupted()
        {
            await Task.Yield();
            yield return new(new(root, "replacement"), true, true);
            throw new IOException("Source unavailable");
        }
        await Assert.ThrowsAsync<IOException>(() => Generator.Generate(directory.Path, root, Interrupted(), 1));
        Assert.Equal(published, File.ReadAllBytes(index));
    }
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~SitemapGuideTest
```

Only the public published page survives. The query string retains its ampersand. When the second source throws, the existing sitemap index remains byte-for-byte unchanged.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Sitemap`. The linked declarations include implementation details and any additional members.

<a name="api-page"></a>

### [`Page`](../src/DotBlaze.Sitemap/Sitemap.cs)

```text
Page(Uri Url, bool IsPublic, bool Published)
```

<a name="api-generator"></a>

### [`Generator`](../src/DotBlaze.Sitemap/Sitemap.cs)

```text
Task Generate(string directory, Uri root, IAsyncEnumerable<Page> pages, int size = 10000)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Missing URL.** Check public and published flags plus the origin. Avoid mixing hosts in one sitemap.
- **Old index remains after refresh.** Inspect generation failures and output permissions. Keep the last good parts until the replacement index is accessible.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/OperationsTest.Packages.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~OperationsTest.Public_metadata
```

[Page metadata and structured data](seo.md) · [Scheduling](scheduling.md)
