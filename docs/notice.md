# Announcements and receipts

Publish an announcement once per scope and track acknowledgement separately for each reader and revision.

[DotBlaze.Notice](../src/DotBlaze.Notice) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.Notice
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Notice/DotBlaze.Notice.csproj
```

Direct project dependencies include [DotBlaze.Settings](../src/DotBlaze.Settings). Keep their versions aligned with the host.

Apply the Settings migration. Pick a stable key per board and derive the actor on the server. Provide separate member and publisher callbacks. Keep both bound to the board scope.

For a new host, review the [migration setup](migrations.md) and run `dotblaze migrate` (SDK fallback `dotnet run -- migrate`) against a development database. The test host prepares its own schema.

<a name="usage"></a>

## Integration steps

1. Read the board before rendering. A null result means there is no published override yet.
2. Permit only publishers to change the message. Pass the version the publisher edited and limit the text to 4,000 characters.
3. Send the displayed revision with the acknowledgement. Read again after publishing to show the current outstanding notice. Preserve actor identifiers across logins.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/NoticeGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Notice;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class NoticeGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        Board For(string actor) => new("shop:9", "policy", actor,
            () => Task.FromResult(true), () => Task.FromResult(actor == "alice"));
        var alice = For("alice");
        Assert.Null(await alice.Read());
        await alice.Publish("Version 1", 0);
        await alice.Acknowledge(1);
        Assert.True((await alice.Read())!.Acknowledged);
        Assert.False((await For("bob").Read())!.Acknowledged);
        await alice.Publish("Version 2", 1);
        Assert.False((await alice.Read())!.Acknowledged);
        await Assert.ThrowsAsync<AuthorizationException>(() => For("bob").Publish("Edited", 2));
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~NoticeGuideTest
```

Alice and Bob see the same policy but only Alice has acknowledged it. A replacement policy requires a fresh receipt and Bob cannot publish.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Notice`. The linked declarations include implementation details and any additional members.

<a name="api-announcement"></a>

### [`Announcement`](../src/DotBlaze.Notice/Notice.cs)

```text
Announcement(string Text, long Revision, bool Acknowledged)
```

<a name="api-board"></a>

### [`Board`](../src/DotBlaze.Notice/Notice.cs)

```text
Board(string scope, string key, string actor, Func<Task<bool>> member, Func<Task<bool>> publisher)
Task Publish(string text, long revision)
Task<Announcement?> Read()
Task Acknowledge(long revision)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Receipt disappears.** Check for a changed actor, scope, board key or new message revision. Receipts apply to one actor and version.
- **A stale tab acknowledges old text.** Reload the current announcement on a revision conflict and require the reader to review it first.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/BusinessTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~BusinessTest.Scoped_history
```

[Typed settings and revisions](settings.md) · [Discussions and mentions](comments.md)
