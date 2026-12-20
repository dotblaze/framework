# Document revisions and approval

Keep a published attachment available while a newer revision is under review. Recover an older file by creating a new revision.

[DotBlaze.Document](../src/DotBlaze.Document) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.Document
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Document/DotBlaze.Document.csproj
```

Direct project dependencies include [DotBlaze.MediaLibrary](../src/DotBlaze.MediaLibrary), [DotBlaze.Workflow](../src/DotBlaze.Workflow). Keep their versions aligned with the host.

Migrate Document, Workflow and MediaLibrary. Select private storage shared with workers. Resolve tenant, actor and reviewer privileges from the current request. The test uses an isolated fake filesystem.

For a new host, review the [migration setup](migrations.md) and run `dotblaze migrate` (SDK fallback `dotnet run -- migrate`) against a development database. The test host prepares its own schema.

<a name="usage"></a>

## Integration steps

1. Submit two attachments under the same owner and document key. Store the returned subject for each revision. The workflow moves from draft to review on submission.
2. Decide using the subject and workflow revision that the reviewer actually saw. Download by subject through the service so access is checked again.
3. Use `Previous` to follow the revision chain. An authorized owner can restore a prior file. Publish the restored revision only after its own review.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/DocumentGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Document;
using DotBlaze.Workflow;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class DocumentGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        var disk = Storage.Fake();
        Documents For(string actor, bool can, string tenant = "one") => new(tenant, actor, () => Task.FromResult(can), disk);
        var author = For("user", true);
        var reviewer = For("other", true);
        var key = await author.Submit("A", "Food", 100, new MemoryStream([1]));
        var later = await author.Submit("A", "Food", 200, new MemoryStream([2]));
        await Assert.ThrowsAsync<AuthorizationException>(() => author.Decide(key, 2, "approve", "self"));
        await Assert.ThrowsAsync<AuthorizationException>(() => For("other", false).Download(key));
        await Assert.ThrowsAsync<AuthorizationException>(() => For("other", true, "two").Download(key));
        await Assert.ThrowsAsync<IOException>(() => DB.Transaction(async () =>
        {
            await reviewer.Decide(key, 2, "approve", "rollback");
            throw new IOException();
        }));
        await reviewer.Decide(key, 2, "approve", "ok");
        await Assert.ThrowsAsync<StaleDecision>(() => reviewer.Decide(key, 2, "return", "late"));
        Assert.Equal(key, Assert.Single(await reviewer.List(), r => r.Published == 1).Subject);
        Assert.Equal(later, Assert.Single(await reviewer.List("review")).Subject);
        Assert.Equal(key, (await reviewer.Previous(later))!.Subject);
        await using var input = await reviewer.Download(key);
        Assert.Equal(1, input.ReadByte());
        await Assert.ThrowsAsync<AuthorizationException>(() => reviewer.Restore(key));
        var restored = await author.Restore(key);
        Assert.NotEqual(key, restored);
        Assert.Equal(later, (await author.Previous(restored))!.Subject);
        Assert.Equal(key, Assert.Single(await author.List(), x => x.Published == 1).Subject);
        await using var copy = await author.Download(restored);
        Assert.Equal(1, copy.ReadByte());
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~DocumentGuideTest
```

Approving the first upload leaves the second under review. The outsider cannot download it. Restore allocates a new subject and copies the original byte while the previous publication stays active.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Document`. The linked declarations include implementation details and any additional members.

<a name="api-documents"></a>

### [`Documents`](../src/DotBlaze.Document/Document.cs)

```text
Documents(string tenant, string actor, Func<Task<bool>> reviewer, IFilesystem disk, Func<WorkItem, Task>? notify = null, Func<WorkItem, Task>? onDecision = null)
Task<string> Submit(string key, string category, long amount, Stream attachment)
Task<List<Revision>> List(string? stage = null)
Task<List<Revision>> Page(int offset, int size)
Task<Revision?> Previous(string subject)
Task<List<Revision>> ReportRows(string source, string group, string? filter)
IAsyncEnumerable<List<Revision>> ReportPages(string source, string group, string? filter, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
Task Decide(string subject, long version, string action, string reason)
Task<Stream> Download(string subject)
Task<string> Restore(string subject)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Stale decision.** Reload the exact subject and workflow revision. Avoid applying a decision to whichever upload is newest.
- **Attachment unavailable.** Check the tenant, actor permissions and configured disk. Keep private files behind the service and review orphan candidates after interrupted writes.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/OperationsTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~OperationsTest.Workflow_binds
```

[Approval workflows](workflow.md) · [Private media and thumbnails](media-library.md) · [Grouped reports and exports](report.md)
