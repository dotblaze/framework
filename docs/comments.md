# Discussions and mentions

Attach a short discussion to one resource. A user who can read the discussion may still lack permission to mention someone.

[DotBlaze.Comments](../src/DotBlaze.Comments) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [Post a comment and notify a teammate](#integration)
- [API reference](#api)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

This package is a [local preview](package-directory.md#local-previews). Use a feed containing matching builds. Target .NET 10 and the DotBlaze 1.5.x line used in this checkout. In an application that does not yet reference this package, run the following from its project directory.

```shell
dotnet add package DotBlaze.Comments
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Comments/DotBlaze.Comments.csproj
```

Direct project dependencies include [DotBlaze.Settings](../src/DotBlaze.Settings). Keep their versions aligned with the host.

Apply the Settings migration. Derive scope, thread key and author from an authorized record and the authenticated identity. Pass individual mention IDs separately from the body.

For a new host, review the [migration setup](migrations.md) and run `dotblaze migrate` (SDK fallback `dotnet run -- migrate`) against a development database. The test host prepares its own schema.

<a name="usage"></a>

## Integration steps

1. Read the thread to get the revision for the reply form. In production the access callback should recheck current membership.
2. Validate every mention against the same tenant. Up to ten supplied IDs are accepted before deduplication. The body must contain 1–2000 characters and cannot be whitespace.
3. Store the new array with optimistic concurrency. If your application sends notifications, schedule them after commit and use the saved mention list.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/CommentsGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Comments;
using DotBlaze.Settings;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class CommentsGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        var thread = new Discussion("shop:9", "order-7", "alice",
            () => Task.FromResult(true), id => Task.FromResult(id == "bob"));
        await thread.Add("Please review", 0, "bob", "bob");
        var snapshot = await thread.Read();
        Assert.Equal("bob", Assert.Single(Assert.Single(snapshot.Value).Mentions));
        await Assert.ThrowsAsync<AuthorizationException>(() => thread.Add("Hello", 1, "outsider"));
        await Assert.ThrowsAsync<StaleSettingException>(() => thread.Add("Late", 0));
        Assert.Single((await thread.Read()).Value);
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~CommentsGuideTest
```

Bob appears once despite the duplicate input. A rejected outsider leaves the thread at a single entry. A submission from an older tab cannot replace it.

<a name="integration"></a>

## Post a comment and notify a teammate

The [SampleApp routes](../samples/SampleApp/routes/web.cs) are available in Development and Testing. Sign in as a verified team member. Prefix each path below with `/_tools/{teamId}` for that team. Follow the [client module](../samples/SampleApp/wwwroot/js/team-tools.js) to send the session cookie and `RequestVerificationToken` on writes. The [controller](../samples/SampleApp/app/Http/Controllers/ToolsController.Collaboration.cs) checks access on each request.

Read `GET /schema`. Use `discussion.revision` for the write and choose a target from `members`. If the discussion is new and team member 27 is authorized, send this body to `POST /comments`.

```json
{ "text": "Please check the totals.", "revision": 0, "mention": 27 }
```

Omit `mention` for an ordinary comment. This endpoint accepts a single optional member ID. The package allows up to ten mention arguments, 2,000 characters per comment and 100 comments per discussion. Plan a new discussion key when the thread is full.

The controller derives the author from the session and checks team access. It saves the comment and database notification inside the transaction and schedules the broadcast after commit. Refresh `discussion.value` after success. On HTTP 409, keep the typed text, show the newer messages and let the author decide whether to post again.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Comments`. The linked declarations include implementation details and any additional members.

<a name="api-comment"></a>

### [`Comment`](../src/DotBlaze.Comments/Comments.cs)

```text
Comment(string Author, string Text, DateTimeOffset Created, string[] Mentions)
```

<a name="api-discussion"></a>

### [`Discussion`](../src/DotBlaze.Comments/Comments.cs)

```text
Discussion(string scope, string key, string actor, Func<Task<bool>> canAccess, Func<string, Task<bool>> mayMention)
Task<SettingValue<Comment[]>> Read()
Task Add(string body, long revision, params string[] mentions)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Discussion full.** The limit is 100 entries. Archive the thread under a retention policy or open a new one.
- **Rejected mention.** Check the recipient resolver before rendering an error. Avoid revealing whether an account exists outside the tenant.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/BusinessTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~BusinessTest.Scoped_history
```

[Typed settings and revisions](settings.md) · [Announcements and receipts](notice.md)
