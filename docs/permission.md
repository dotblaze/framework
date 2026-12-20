# Scoped roles and permissions

Grant editing in one workspace and verify that the same actor gains no privileges in a second workspace.

[DotBlaze.Permission](../src/DotBlaze.Permission) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.Permission
```

Apply the permission migrations. Decide on a stable scope, identity aliases and an allowlist of permission codes. Register policy checks in your provider. [EditorialPanel](../samples/SampleApp/app/Editorial/EditorialPanel.cs) connects Gate to the store.

For a new host, review the [migration setup](migrations.md) and run `dotblaze migrate` (SDK fallback `dotnet run -- migrate`) against a development database. The test host prepares its own schema.

<a name="usage"></a>

## Integration steps

1. Use `Permissions.Identity` consistently. The alias and key type matter, so preserve them when reading an ID from a route.
2. Create roles with allowed codes. Read the directory revision and submit that same revision with every grant, revoke or role change.
3. Recheck membership in the supplied callback even when grants remain in storage. Keep management authorization around mutations and check the individual record in its policy.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/PermissionGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Permission;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class PermissionGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        var one = Permissions.Identity("user", 1);
        var other = Permissions.Identity("user", "1");
        var active = true;
        Permissions Store(string scope) => new(scope, ["edit"], key => Task.FromResult(active && key == one));
        var a = Store("one");
        var b = Store("two");
        await a.SetRole("editor", ["edit"], 0);
        await b.SetRole("editor", ["edit"], 0);
        await a.AssignRole(one, "editor", 1);
        await a.AssignRole(one, "editor", 2);
        Assert.Single(Assert.Single((await a.Read()).Roles).Members);
        Assert.True(await a.HasPermission(one, "edit"));
        Assert.False(await a.HasPermission(other, "edit"));
        Assert.False(await b.HasPermission(one, "edit"));
        Assert.False(await a.HasPermission(one, "unknown"));
        await Assert.ThrowsAsync<StaleRolesException>(() => a.RevokeRole(one, "editor", 2));
        await Assert.ThrowsAsync<ArgumentException>(() => a.SyncRoles(one, ["unknown"], 3));
        Assert.True(await a.HasPermission(one, "edit"));
        active = false;
        Assert.False(await a.HasPermission(one, "edit"));
        active = true;
        await Assert.ThrowsAsync<ArgumentException>(() => a.DeleteRole("editor", 3));
        await a.RevokeRole(one, "editor", 3);
        Assert.False(await a.HasPermission(one, "edit"));
        await a.DeleteRole("editor", 4);
        Assert.Empty((await a.Read()).Roles);
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~PermissionGuideTest
```

The test distinguishes numeric and text identities, separate scopes and inactive members. The final deletion leaves no roles in the first directory.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Permission`. The linked declarations include implementation details and any additional members.

<a name="api-role"></a>

### [`Role`](../src/DotBlaze.Permission/Permissions.cs)

```text
Role(string Name, string[] Permissions, string[] Members)
```

<a name="api-roledirectory"></a>

### [`RoleDirectory`](../src/DotBlaze.Permission/Permissions.cs)

```text
RoleDirectory(long Revision, Role[] Roles)
```

<a name="api-stalerolesexception"></a>

### [`StaleRolesException`](../src/DotBlaze.Permission/Permissions.cs)

```text
StaleRolesException()
```

<a name="api-permissions"></a>

### [`Permissions`](../src/DotBlaze.Permission/Permissions.cs)

```text
Permissions(string scope, IEnumerable<string> codes, Func<string, Task<bool>> member)
string Identity(string alias, object id)
Task<bool> HasPermission(string subject, string code)
Task<RoleDirectory> Read()
Task SetRole(string name, IEnumerable<string> permissions, long revision)
Task DeleteRole(string name, long revision)
Task AssignRole(string subject, string name, long revision)
Task RevokeRole(string subject, string name, long revision)
Task SyncRoles(string subject, IEnumerable<string> names, long revision)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **StaleRolesException.** Reload the entire directory before applying another edit. Role definitions and membership share a revision.
- **Unexpected denial.** Compare the configured codes, current scope and subject format. Check the membership callback with the authenticated principal.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/EditorialTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~EditorialTest.Roles_are
```

[Role management in Panel](panel-permission.md) · [Transactional activity history](activity-log.md) · [Authorization](authorization.md)
