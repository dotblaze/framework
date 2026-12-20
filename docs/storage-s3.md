# S3 object storage

Store a private object under a scoped key, list it and remove it. Separate application behavior from a live check of signing and endpoint configuration.

[DotBlaze.Storage.S3](../src/DotBlaze.Storage.S3) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [API reference](#api)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

Target .NET 10 and the DotBlaze 1.5.x line used in this checkout. In an application that does not yet reference this package, run the following from its project directory.

```shell
dotnet add package DotBlaze.Storage.S3
```

The [template disk](../templates/dotblaze-app/config/Filesystems.cs) reads `AWS_ACCESS_KEY_ID`, `AWS_SECRET_ACCESS_KEY`, `AWS_BUCKET` and optional `AWS_ENDPOINT`. Set the bucket region explicitly. Provision a private bucket and supply credentials via the host. Use a dedicated prefix for the application.

<a name="usage"></a>

## Integration steps

1. Resolve `Storage.Disk("s3")` after verifying access to the parent record. Construct paths from trusted tenant and record identifiers. Keep the bucket name outside the object key.
2. Use `Put`, `Get` or `ReadStream` and dispose downloaded streams. The current driver copies a read into memory. Limit object sizes accordingly. `Files` lists one level at a time.
3. For private downloads authorize first, then call `TemporaryUrl` with a short lifetime. A plain `Url` does not grant access. Treat signed URLs as temporary credentials.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/StorageS3GuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class StorageS3GuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        var disk = Storage.Fake("s3");
        const string key = "tenant-7/docs/hello.txt";
        await disk.Put(key, "hello");
        Assert.Equal("hello", await disk.Get(key));
        Assert.Equal(key, Assert.Single(await disk.Files("tenant-7/docs")));
        await disk.Delete(key);
        Assert.False(await disk.Exists(key));
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~StorageS3GuideTest
```

The fake returns the stored content, lists the scoped path and reports absence after deletion. For the existing integration test below, start a disposable S3-compatible service, create an empty bucket named `dotblaze` and set `DOTBLAZE_TEST_S3_ENDPOINT` to its loopback URL. The test uses local fixture credentials, verifies a signed GET and deletes its test object. It returns early when the variable is absent.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Drivers`. The linked declarations include implementation details and any additional members.

<a name="api-s3driver"></a>

### [`S3Driver`](../src/DotBlaze.Storage.S3/S3Driver.cs)

```text
IFilesystem Create(IConfigurationSection disk, string contentRoot)
```

<a name="api-s3filesystem"></a>

### [`S3Filesystem`](../src/DotBlaze.Storage.S3/S3Driver.cs)

```text
S3Filesystem(IAmazonS3 client, string bucket, string? root, string? url, string? endpoint, bool pathStyle, string region)
Task Put(string path, Stream content)
Task<Stream> ReadStream(string path)
Task<bool> Exists(string path)
Task Delete(string path)
Task<long> Size(string path)
Task<IReadOnlyList<string>> Files(string directory = "")
string Url(string path)
string TemporaryUrl(string path, TimeSpan expires)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Bucket missing or access denied.** Check the bucket name, endpoint, region and permissions for listing, reading, writing and deleting independently.
- **Signature mismatch.** Check clock, endpoint host and path-style setting. For a local path-style service set `filesystems__disks__s3__use_path_style_endpoint=true`. Preserve the signed host and query when sending the URL.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/DotBlaze.Tests/HttpStorageTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/DotBlaze.Tests --filter FullyQualifiedName~StorageTest.S3_disk_against_s3_compatible_server
```

[Filesystem](filesystem.md) · [Private media and thumbnails](media-library.md) · [Snapshots and restore checks](backup.md)
