# Role management in Panel

Let a team administrator review and confirm role changes while preventing removal of the last administrator.

[DotBlaze.Panel.Permission](../src/DotBlaze.Panel.Permission) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.Panel.Permission
```

Direct project dependencies include [DotBlaze.Panel](../src/DotBlaze.Panel), [DotBlaze.Permission](../src/DotBlaze.Permission). Keep their versions aligned with the host.

Migrate the permission and audit tables. Use [EditorialPanel](../samples/SampleApp/app/Editorial/EditorialPanel.cs) as the registration model. Supply `RoleManager` with an access resolver and an audit callback. Seed the initial administrator before exposing the screen.

<a name="usage"></a>

## Integration steps

1. Build `RoleAccess` from the active team store, current operator and a dictionary of eligible member IDs to labels. Return only verified members in that team.
2. Visit `/editorial/{team}/roles`. Select a member or role, toggle choices, review the diff and confirm. Preserve the locked revision between calls.
3. Record the audit diff in the same transaction. Reopen the page after a concurrent edit so the operator can review the new grant set.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/PanelPermissionGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) runs the SampleApp host. Leave its providers and routes enabled.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Permission;
using System.Net;
using SampleApp.Models;
using static SampleApp.Editorial.EditorialTeam;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class PanelPermissionGuideTest(BlogApp app) : IClassFixture<BlogApp>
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
        var roles = root + "/roles";
        Assert.Equal(HttpStatusCode.Forbidden, (await reviewer.GetAsync(roles)).StatusCode);
        var manager = await LiveDriver.Find(admin, roles, "panel::role-manager");
        async Task Toggle(string subject, string role)
        {
            (await manager.Call("Edit", "member", subject)).EnsureSuccessStatusCode();
            (await manager.Call("Toggle", role)).EnsureSuccessStatusCode();
            (await manager.Call("Review")).EnsureSuccessStatusCode();
            Assert.Contains("Confirm changes", manager.Html);
            (await manager.Call("Confirm")).EnsureSuccessStatusCode();
        }
        await Toggle(Subject(a), "admin");
        Assert.Contains("last role administrator", manager.Html);
        (await manager.Set(new { NewRole = "temporary" }, ("Create", []))).EnsureSuccessStatusCode();
        (await manager.Call("Toggle", "posts.view")).EnsureSuccessStatusCode();
        (await manager.Call("Review")).EnsureSuccessStatusCode();
        (await manager.Call("Confirm")).EnsureSuccessStatusCode();
        Assert.Contains("temporary", manager.Html);
        (await manager.Call("Edit", "role", "temporary")).EnsureSuccessStatusCode();
        (await manager.Call("ReviewDeletion")).EnsureSuccessStatusCode();
        (await manager.Call("Confirm")).EnsureSuccessStatusCode();
        Assert.DoesNotContain("temporary", manager.Html);
        var staleManager = await LiveDriver.Find(admin, roles, "panel::role-manager");
        (await staleManager.Call("Edit", "member", Subject(r))).EnsureSuccessStatusCode();
        (await staleManager.Call("Toggle", "editor")).EnsureSuccessStatusCode();
        (await staleManager.Call("Review")).EnsureSuccessStatusCode();
        await Toggle(Subject(e), "editor");
        Assert.Contains("Changes saved", manager.Html);
        (await staleManager.Call("Confirm")).EnsureSuccessStatusCode();
        Assert.Contains("Roles changed", staleManager.Html);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.Set(new { Revision = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.Call("Confirm")).StatusCode);
    }
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~PanelPermissionGuideTest
```

The reviewer receives 403. The last administrator cannot remove their own access. A temporary role can be created and deleted. A second administrator tab reports a stale revision instead of silently overwriting changes.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Panel.Permission`. The linked declarations include implementation details and any additional members.

<a name="api-roleaccess"></a>

### [`RoleAccess`](../src/DotBlaze.Panel.Permission/RoleManager.cs)

```text
RoleAccess(Permissions Store, string Operator, IReadOnlyDictionary<string, string> Members)
```

<a name="api-rolechange"></a>

### [`RoleChange`](../src/DotBlaze.Panel.Permission/RoleManager.cs)

```text
RoleChange(string Scope, string Operator, string Kind, string Target, string[] Before, string[] After)
```

<a name="api-rolemanager"></a>

### [`RoleManager`](../src/DotBlaze.Panel.Permission/RoleManager.cs)

```text
RoleManager(Func<PanelContext, Task<RoleAccess>> resolve, Func<RoleChange, Task> audit)
string GetId()
```

<a name="api-rolespage"></a>

### [`RolesPage`](../src/DotBlaze.Panel.Permission/RoleManager.cs)

```text
Task<bool> CanAccess()
```

<a name="api-rolescomponent"></a>

### [`RolesComponent`](../src/DotBlaze.Panel.Permission/RoleManager.cs)

```text
RolesComponent(PanelRuntime runtime)
void Edit(string kind, string target)
void Create()
void ReviewDeletion()
void Toggle(string value)
void Review()
void Cancel()
Task Confirm()
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Roles page inaccessible.** Check panel registration, tenant resolution and the management abilities assigned to the initial administrator.
- **Confirm rejected.** Start another review after changing a selection. Send only the action arguments expected by the component. Never overwrite locked revision state.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/EditorialTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~EditorialTest.Manager_search
```

[Scoped roles and permissions](permission.md) · [Transactional activity history](activity-log.md) · [Panel](panel.md)
