# Private media and thumbnails

Attach an image to a private record and generate a thumbnail. Verify rollback cleanup and access checks before serving any bytes.

[DotBlaze.MediaLibrary](../src/DotBlaze.MediaLibrary) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [Upload and retrieve a private attachment](#integration)
- [API reference](#api)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

This package is a [local preview](package-directory.md#local-previews). Use a feed containing matching builds. Target .NET 10 and the DotBlaze 1.5.x line used in this checkout. In an application that does not yet reference this package, run the following from its project directory.

```shell
dotnet add package DotBlaze.MediaLibrary
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.MediaLibrary/DotBlaze.MediaLibrary.csproj
```

Direct project dependencies include [DotBlaze.Image](../src/DotBlaze.Image). Keep their versions aligned with the host.

Migrate media metadata. Choose a private filesystem and a stable tenant key. The authorization function must resolve the parent record for the current caller. The test substitutes fixed answers and fake disks.

For a new host, review the [migration setup](migrations.md) and run `dotblaze migrate` (SDK fallback `dotnet run -- migrate`) against a development database. The test host prepares its own schema.

<a name="usage"></a>

## Integration steps

1. Attach the upload under a record key and collection. Validate upload limits at ingress. On a transaction rollback verify that no original remains.
2. Use `AttachImage` for an image. For queued conversion configure the worker to use the same named disk. Pass the media ID through the job and make retries safe.
3. Use the authorized library to list and open attachments. Dispose returned streams. The [orphan utilities](../src/DotBlaze.MediaLibrary/Orphans.cs) can identify interrupted writes for review.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/MediaLibraryGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.MediaLibrary;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class MediaLibraryGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        var disk = Storage.Fake();
        var library = new Library("sample", disk, _ => Task.FromResult(true));
        await Assert.ThrowsAsync<IOException>(() => DB.Transaction(async () =>
        {
            await library.Attach("p", "docs", "file", new MemoryStream([1]));
            throw new IOException();
        }));
        Assert.Empty(await disk.Files("media"));
        using var png = new MemoryStream(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
        var id = await library.AttachImage("p", "pictures", "cover.png", png);
        Assert.Equal(id, Assert.Single(await library.List("p", "pictures")).Id);
        await library.Thumbnail(id);
        await Assert.ThrowsAsync<AuthorizationException>(() => new Library("sample", disk, _ => Task.FromResult(false)).List("p", "pictures"));
        await using var thumbnail = await library.OpenThumbnail(id);
        using var image = Image.Read(thumbnail);
        Assert.True(image.Width <= 320);
        var workers = Storage.Fake("workers");
        png.Position = 0;
        var queued = await Library.QueueImage("sample", "workers", "p", "pictures", "queued.png", png);
        var job = new ThumbnailJob { Tenant = "sample", Disk = "workers", MediaId = queued };
        await job.Handle();
        await job.Handle();
        await using var converted = await new Library("sample", workers, _ => Task.FromResult(true)).OpenThumbnail(queued);
        Assert.True(converted.Length > 0);
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~MediaLibraryGuideTest
```

The forced rollback leaves no file. The denied caller cannot list media. The thumbnail is at most 320 pixels wide. Two job executions still leave a readable conversion.

<a name="integration"></a>

## Upload and retrieve a private attachment

The [SampleApp routes](../samples/SampleApp/routes/web.cs) are available in Development and Testing. Sign in as a verified team member. Prefix each path below with `/_tools/{teamId}` for that team. Follow the [client module](../samples/SampleApp/wwwroot/js/team-tools.js) to send the session cookie and `RequestVerificationToken` on writes. The [controller](../samples/SampleApp/app/Http/Controllers/ToolsController.Collaboration.cs) checks access on each request.

As a team administrator, choose a file between 1 and 1,000,000 bytes. Send `POST /media` as multipart form data with the field name `attachment`. The controller takes the base filename and rejects blank names, control characters and names longer than 120 characters. The entire request is limited to 1,100,000 bytes.

Inside the linked client module, the existing `api` helper accepts a `FormData` body and sets the verification header. Pass it a file from the upload input as follows.

```javascript
const file = document.querySelector('input[name="attachment"]').files[0];
if (!file) throw new Error('Select a file first.');
const body = new FormData();
body.append('attachment', file);
await api('/media', body);
const files = await api('/media?page=1');
console.table(files);
```

Let the browser supply the multipart boundary. The upload response confirms the save. The list returns IDs and filenames, with pages starting at 1. As a team member, use a returned ID in `GET /media/{id}` to download `attachment.bin`. Keep the disk path private. Test access again after removing membership.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.MediaLibrary`. The linked declarations include implementation details and any additional members.

<a name="api-thumbnailjob"></a>

### [`ThumbnailJob`](../src/DotBlaze.MediaLibrary/MediaLibrary.cs)

```text
Task Handle()
```

<a name="api-library"></a>

### [`Library`](../src/DotBlaze.MediaLibrary/MediaLibrary.cs)

```text
Library(string tenant, IFilesystem disk, Func<string, Task<bool>> canRead)
Task<long> Attach(string subject, string collection, string filename, Stream data, int position = 0, Func<long, Task>? enqueue = null)
Task<Stream> Open(long id)
Task<long> AttachImage(string subject, string collection, string filename, Stream input, int position = 0)
Task<long> QueueImage(string tenant, string diskName, string subject, string collection, string filename, Stream input, int position = 0)
Task<List<Asset>> List(string subject, string collection, int page = 1)
Task Thumbnail(long id)
Task<Stream> OpenThumbnail(long id)
Task Convert(long id, Func<Stream, Task<Stream>> resize)
Task Detach(string subject)
Task Purge(DateTimeOffset before)
```

<a name="api-orphans"></a>

### [`Orphans`](../src/DotBlaze.MediaLibrary/Orphans.cs)

```text
Task<string[]> Scan(IFilesystem disk)
Task Remove(IFilesystem disk, IEnumerable<string> approved)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Missing thumbnail.** Check whether the transaction committed and whether the queue worker can read the original disk. Rewind a reused input stream before the next upload.
- **Access unexpectedly granted.** Replace the constant test predicate with record-specific policy and tenant checks. Keep the disk private even when IDs are opaque.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/ReleaseTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~ReleaseTest.Rollback_cleans
```

[Filesystem](filesystem.md) · [Images](images.md) · [Document revisions and approval](document.md)
