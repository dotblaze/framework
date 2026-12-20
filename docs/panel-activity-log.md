# Record activity timelines

Show a filtered history on a record page while letting users without audit permission continue to see the record.

[DotBlaze.Panel.ActivityLog](../src/DotBlaze.Panel.ActivityLog) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.Panel.ActivityLog
```

Direct project dependencies include [DotBlaze.Panel](../src/DotBlaze.Panel), [DotBlaze.ActivityLog](../src/DotBlaze.ActivityLog). Keep their versions aligned with the host.

Apply the activity migration. Attach `Timeline` in [EditorialPanel](../samples/SampleApp/app/Editorial/EditorialPanel.cs). Its resolver returns an `AuditSubject` only when the record belongs to the active team and the viewer passes `audit.view`.

<a name="usage"></a>

## Integration steps

1. Match the subject type and key used by the activity writer. Specify which fields the page can disclose, such as Title.
2. Generate an actual edit through the resource. This exercises authorization and the application observer together.
3. Request the detail page with `event=updated`. Compare a reviewer with an editor. A null subject hides the entire section for an unauthorized viewer.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/PanelActivityLogGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) runs the SampleApp host. Leave its providers and routes enabled.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.ActivityLog;
using System.Net;
using SampleApp.Models;
using static SampleApp.Editorial.EditorialTeam;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class PanelActivityLogGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Exercise()
    {
        var admin = await app.SignUp("manager@editorial.test");
        var editor = await app.SignUp("editor@editorial.test");
        var reviewer = await app.SignUp("reviewer@editorial.test");
        var outsider = await app.SignUp("outsider@editorial.test");
        Task<long> UserId(string name) => app.Run(async () => (await User.Where(u => u.Email == name + "@editorial.test").FirstOrFail()).Id);
        var a = await UserId("manager");
        var e = await UserId("editor");
        var r = await UserId("reviewer");
        var first = await app.Run(() => Seed("First", a, e, r));
        var root = $"/editorial/{first.TeamId}";
        var view = $"{root}/posts/{first.Id}";
        var edit = view + "/edit";
        var roles = root + "/roles";
        var manager = await LiveDriver.Find(admin, roles, "panel::role-manager");
        async Task Toggle(string subject, string role)
        {
            (await manager.Call("Edit", "member", subject)).EnsureSuccessStatusCode();
            (await manager.Call("Toggle", role)).EnsureSuccessStatusCode();
            (await manager.Call("Review")).EnsureSuccessStatusCode();
            Assert.Contains("Confirm changes", manager.Html);
            (await manager.Call("Confirm")).EnsureSuccessStatusCode();
        }
        await Toggle(Subject(e), "editor");
        var live = await LiveDriver.Find(editor, edit, "panel::resource-page");
        (await live.Set(new Dictionary<string, object?> { ["Data.Title"] = "New headline" }, ("Save", []))).EnsureSuccessStatusCode();
        await app.AssertDatabaseHas("editorial_posts", new { id = first.Id, title = "New headline" });
        var timeline = await reviewer.GetStringAsync(view + "?event=updated");
        Assert.Contains("Activity history", timeline);
        Assert.Contains("Shared headline", timeline);
        Assert.DoesNotContain("Activity history", await editor.GetStringAsync(view));
    }
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~PanelActivityLogGuideTest
```

After a title change the reviewer sees Activity history and the previous title. The editor sees no history section even though they could edit the post.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Panel.ActivityLog`. The linked declarations include implementation details and any additional members.

<a name="api-auditsubject"></a>

### [`AuditSubject`](../src/DotBlaze.Panel.ActivityLog/Timeline.cs)

```text
AuditSubject(string Scope, string Type, string Key, IReadOnlyList<string> Fields)
```

<a name="api-timelineitem"></a>

### [`TimelineItem`](../src/DotBlaze.Panel.ActivityLog/Timeline.cs)

```text
TimelineItem(DateTime Time, string Actor, string Action, Dictionary<string, Change> Changes)
```

<a name="api-timelineview"></a>

### [`TimelineView`](../src/DotBlaze.Panel.ActivityLog/Timeline.cs)

```text
TimelineView(List<TimelineItem> Items, int Page, bool More, string Actor, string Action)
string Link(int page)
```

<a name="api-timeline"></a>

### [`Timeline`](../src/DotBlaze.Panel.ActivityLog/Timeline.cs)

```text
Timeline(Func<PanelView, Task<AuditSubject?>> authorize)
string GetId()
Task<object?> Load(PanelView page)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Empty timeline.** Check that the observer was registered before the write, that the transaction committed and that scope, key and event match.
- **Unexpected disclosure.** Recheck authorization in the resolver each time. Narrow the subject field list even if the database contains other safe fields.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/EditorialTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~EditorialTest.Manager_search
```

[Transactional activity history](activity-log.md) · [Role management in Panel](panel-permission.md)
