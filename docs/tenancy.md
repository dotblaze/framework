# Tenant context and isolation

Run the same cache operation for two tenants and restore the outer context after a background operation finishes.

[DotBlaze.Tenancy](../src/DotBlaze.Tenancy) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.Tenancy
```

Choose stable positive IDs. For shared database models implement `ITenantOwned` and register `Tenant.Protect<TeamNote>()` at boot. See [TeamPanel](../samples/SampleApp/app/Workspaces/TeamPanel.cs) for the middleware registration and membership check.

<a name="usage"></a>

## Integration steps

1. Authenticate the caller and authorize the requested tenant before entering its scope. A numeric route value alone never grants access.
2. Wrap awaited jobs in `Tenant.Run`. Use `Tenant.Put` and `Tenant.Get` for scoped keys and `Tenant.Disk` for tenant files.
3. Check that the outer context returns after nested work. Filter raw table queries explicitly and recheck access before handling jobs queued under old memberships.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/TenancyGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Tenancy;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class TenancyGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        Assert.Null(Tenant.Current);
        await Tenant.Run(11, async () =>
        {
            await Tenant.Put("label", "North");
            await Assert.ThrowsAsync<AuthorizationException>(() =>
                Tenant.Run(12, () => Task.CompletedTask));
        });
        await Tenant.Run(12, () => Tenant.Put("label", "South"));
        await Tenant.Run(11, async () => Assert.Equal("North", await Tenant.Get<string>("label")));
        Assert.Null(Tenant.Current);
        Assert.Throws<AuthorizationException>(() => Tenant.Id);
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~TenancyGuideTest
```

Both tenants can use the key `label` in separate scopes. Switching tenant inside an active scope is denied. Leaving the job clears the context and reading a required ID then fails.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Tenancy`. The linked declarations include implementation details and any additional members.

<a name="api-tenant"></a>

### [`Tenant`](../src/DotBlaze.Tenancy/Tenant.cs)

```text
void Enter(long id)
Task Run(long id, Func<Task> work)
void Protect<T>()
Task<T?> Get<T>(string key)
Task Put<T>(string key, T value, TimeSpan? ttl = null)
Task<bool> Forget(string key)
IFilesystem Disk(string? disk = null)
```

<a name="api-tenantmiddleware"></a>

### [`TenantMiddleware`](../src/DotBlaze.Tenancy/Tenant.cs)

```text
Task Handle(HttpContext context, Func<Task> next)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Unexpected authorization exception.** Enter the authorized scope before model binding or querying a protected record.
- **Worker sees a previous tenant.** Avoid storing a tenant ID on a singleton. Await the entire operation within its own scope and test successive jobs with different IDs.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/WorkspaceTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~WorkspaceTest.Queue_model
```

[Teams and invitations](panel-teams.md) · [Typed settings and revisions](settings.md) · [Queues](queues.md)
