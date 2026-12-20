# Feature flags and gradual rollout

Roll out a feature to a stable subset of a tenant and turn it off for everyone with one revisioned update.

[DotBlaze.Pennant](../src/DotBlaze.Pennant) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.Pennant
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Pennant/DotBlaze.Pennant.csproj
```

Direct project dependencies include [DotBlaze.Settings](../src/DotBlaze.Settings). Keep their versions aligned with the host.

Apply Settings migrations. Define a lowercase flag key, a tenant scope and an audit callback. Authorize configuration changes before calling `Configure`. The empty callback is limited to this test.

For a new host, review the [migration setup](migrations.md) and run `dotblaze migrate` (SDK fallback `dotnet run -- migrate`) against a development database. The test host prepares its own schema.

<a name="usage"></a>

## Integration steps

1. Start with a disabled default. Save a rollout with a percentage from 0 through 100 and the current settings revision.
2. Pass a stable actor key to `Active`. Use the same key conventions in controllers and workers. Enabled flags consult explicit overrides before evaluating the cohort.
3. Disable the flag to block the entire rollout. Continue checking business permissions independently. For isolated unit tests inject `IFlag` and configure a `FakeFlag`.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/PennantGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Pennant;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class PennantGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        var flag = new Flag("demo", "tenant", _ => Task.CompletedTask);
        await flag.Configure(new(true, 100), 0);
        Assert.True(await flag.Active("one"));
        var worker = new Flag("demo", "tenant", _ => Task.CompletedTask);
        await flag.Configure(new(true, 50), 1);
        foreach (var user in new[] { "one", "two", "three" })
            Assert.Equal(await flag.Active(user), await worker.Active(user));
        await flag.Configure(new(false, 100), 2);
        Assert.False(await worker.Active("one"));
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~PennantGuideTest
```

The full rollout allows the user. Two instances agree at 50 percent. The disabled rule returns false even with a configured percentage of 100.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Pennant`. The linked declarations include implementation details and any additional members.

<a name="api-rollout"></a>

### [`Rollout`](../src/DotBlaze.Pennant/Pennant.cs)

```text
Rollout(bool Enabled, int Percent, Dictionary<string, bool>? Overrides = null)
```

<a name="api-fakeflag"></a>

### [`FakeFlag`](../src/DotBlaze.Pennant/Pennant.cs)

```text
FakeFlag(bool fallback = false)
void Set(string user, bool enabled)
Task<bool> Active(string user)
```

<a name="api-flag"></a>

### [`Flag`](../src/DotBlaze.Pennant/Pennant.cs)

```text
Flag(string name, string tenant, Func<Rollout, Task> audit)
Task Configure(Rollout value, long revision)
Task<bool> Active(string user)
bool Evaluate(Rollout rule, string user)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Users change cohort.** Check whether the actor key, tenant or flag name changed. Avoid session IDs as the cohort key.
- **Change did not persist.** Inspect the supplied revision and the audit callback. The audit write shares the configuration transaction.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/OperationsTest.Packages.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~OperationsTest.Flags_translations
```

[Typed settings and revisions](settings.md) · [Transactional activity history](activity-log.md)
