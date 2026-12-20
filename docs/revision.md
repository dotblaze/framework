# Versioned snapshots

Keep an immutable series of JSON snapshots for a small draft. Restore an old value while preserving evidence of later edits.

[DotBlaze.Revision](../src/DotBlaze.Revision) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.Revision
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Revision/DotBlaze.Revision.csproj
```

Direct project dependencies include [DotBlaze.Settings](../src/DotBlaze.Settings). Keep their versions aligned with the host.

Apply the Settings migration. Use a stable lowercase scope, a key per object and a serializable reference type. Store a schema version inside your DTO if its shape may change.

For a new host, review the [migration setup](migrations.md) and run `dotblaze migrate` (SDK fallback `dotnet run -- migrate`) against a development database. The test host prepares its own schema.

<a name="usage"></a>

## Integration steps

1. Resolve access for the current actor on each call. The example uses a local flag so a test can revoke it.
2. Read `Current()` for the value and revision the editor saw. Pass that revision to `Save`. The new head and numbered snapshot are written in the same transaction.
3. To undo a change, supply the historical number and the current expected head. Reload the new revision before editing again.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/RevisionGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Revision;
using DotBlaze.Settings;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class RevisionGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        var allowed = true;
        var history = new History<string>("shop:9", "draft-7", () => Task.FromResult(allowed));
        await history.Save("draft", 0);
        await history.Save("review", 1);
        await history.Restore(1, 2);
        Assert.Equal("draft", await history.Read(3));
        Assert.Equal("review", await history.Read(2));
        await Assert.ThrowsAsync<StaleSettingException>(() => history.Restore(1, 2));
        allowed = false;
        await Assert.ThrowsAsync<AuthorizationException>(() => history.Current());
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~RevisionGuideTest
```

Restoring snapshot 1 after two saves creates revision 3. Revision 2 remains readable. A stale restore and a read after revocation both fail.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Revision`. The linked declarations include implementation details and any additional members.

<a name="api-history-t"></a>

### [`History<T>`](../src/DotBlaze.Revision/Revision.cs)

```text
History<T>(string scope, string key, Func<Task<bool>> allowed)
Task<SettingValue<T?>> Current()
Task<T> Read(long number)
Task Save(T value, long expected)
Task Restore(long number, long expected)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **StaleSettingException.** Show the current head and let the editor reconcile their changes. Never retry against a newer revision silently.
- **Missing history.** Numbers start at one. An absent positive number raises `KeyNotFoundException`. Check scope and object key before assuming corruption.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/BusinessTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~BusinessTest.Scoped_history
```

[Typed settings and revisions](settings.md) · [Document revisions and approval](document.md)
