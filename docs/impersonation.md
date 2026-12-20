# Read-only support sessions

Inspect a reported issue from a restricted support view while retaining the real operator identity and recording the reason.

[DotBlaze.Impersonate](../src/DotBlaze.Impersonate) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.Impersonate
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Impersonate/DotBlaze.Impersonate.csproj
```

The sample exposes `/_support/{team}` in its development and test routes. Review [web routes](../samples/SampleApp/routes/web.cs) and [SupportController](../samples/SampleApp/app/Http/Controllers/SupportController.cs) before adding a route to another host. Require authenticated sessions and audit storage.

<a name="usage"></a>

## Integration steps

1. Reauthenticate the operator and validate a reason. Resolve the target under current team membership. Never use test passwords in a real host.
2. Start the scoped session and verify the session cookie rotates. Limit the supported surface to approved reads, including any secondary requests.
3. Recheck permission and expiry on every request. Provide an explicit end action. The fixture uses the framework clock to cross the expiration boundary.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/ImpersonateGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) runs the SampleApp host. Leave its providers and routes enabled.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Impersonate;
using System.Net;
using SampleApp.Models;
using static SampleApp.Editorial.EditorialTeam;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class ImpersonateGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Exercise()
    {
        using var clock = Date.Freeze(Date.UtcNow);
        var (admin, cookies) = app.BrowserWithCookies();
        await app.SignUp("support@editorial.test", admin);
        var editor = await app.SignUp("target@editorial.test");
        await app.SignUp("observer@editorial.test");
        Task<long> Id(string name) => app.Run(async () => (await User.Where(u => u.Email == name + "@editorial.test").FirstOrFail()).Id);
        var (a, e, r) = (await Id("support"), await Id("target"), await Id("observer"));
        var team = (await app.Run(() => Seed("Support", a, e, r))).TeamId;
        var path = $"/_support/{team}";
        string Cookie() => cookies.GetCookies(admin.BaseAddress!)[".dotblaze.session"]!.Value;
        Task<HttpResponseMessage> Start() => admin.Submit(path, path + "/start",
            new() { ["reason"] = "Check titles", ["password"] = "password123" });
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.GetAsync(path)).StatusCode);
        var before = Cookie();
        Assert.Equal(path, (await Start()).Location());
        Assert.NotEqual(before, Cookie());
        Assert.Contains("Read-only support", await admin.GetStringAsync(path));
        Assert.Equal(HttpStatusCode.Forbidden, (await Start()).StatusCode);
        clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(path)).StatusCode);
        Assert.Contains("Start support", await admin.GetStringAsync(path));
    }
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~ImpersonateGuideTest
```

An editor is denied. The privileged operator enters a read-only view, cannot start a nested session and loses access after the clock advances. A subsequent visit shows the start form again.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Impersonate`. The linked declarations include implementation details and any additional members.

<a name="api-delegation"></a>

### [`Delegation`](../src/DotBlaze.Impersonate/Impersonate.cs)

```text
Delegation(string Tenant, string Operator, string Target, string Reason, DateTimeOffset Expires)
```

<a name="api-supportsession"></a>

### [`SupportSession`](../src/DotBlaze.Impersonate/Impersonate.cs)

```text
SupportSession(string tenant, Func<Delegation, Task<bool>> permitted, Func<Delegation, string, Task> audit)
Task Start(string target, string reason, Func<Task<bool>> reauthenticate)
Task<Delegation?> Current(bool sensitive = false)
Task<T> ReadAsTarget<T>(Func<Delegation, Task<T>> authorizedRead)
Task Stop()
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Route missing.** Check the application environment and explicit route registration. Installing the package alone does not publish the sample controller.
- **Session ends early.** Verify permissions, membership, expiry and session continuity. Inspect the audit history using the operator identity.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/EditorialTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~EditorialTest.Support_rechecks
```

[Transactional activity history](activity-log.md) · [Session](session.md) · [Scoped roles and permissions](permission.md)
