# Typed settings and revisions

Give each tenant a configurable integer limit and detect concurrent edits even when another administrator resets the override.

[DotBlaze.Settings](../src/DotBlaze.Settings) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.Settings
```

Apply the package migration for `app_settings`. Use a lowercase scope up to 96 characters and a lowercase key up to 128. Scope permits letters, digits, dots, underscores, colons and hyphens. The key excludes colons.

For a new host, review the [migration setup](migrations.md) and run `dotblaze migrate` (SDK fallback `dotnet run -- migrate`) against a development database. The test host prepares its own schema.

<a name="usage"></a>

## Integration steps

1. Supply a valid fallback and a predicate that handles every allowed value. Omitting the scope shares the application setting.
2. Return value, override flag and revision together to the editor. Require the same revision on `Set` and `Reset`. Keep authorization outside the storage class.
3. Use `ReadFresh` when a worker needs the current database value. The rollback test shows why an uncommitted value must never become the shared value.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/SettingsGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Settings;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class SettingsGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        Setting<int> Limit(string scope) => new("max", 10, n => n is > 0 and <= 100, scope);
        var a = Limit("tenant:1");
        var b = Limit("tenant:2");
        await a.Set(15, 0);
        Assert.Equal(15, (await a.Read()).Value);
        await Assert.ThrowsAsync<StaleSettingException>(() => a.Set(20, 0));
        await Assert.ThrowsAsync<ArgumentException>(() => a.Set(101, 1));
        await Assert.ThrowsAsync<InvalidOperationException>(() => DB.Transaction(async () =>
        {
            await a.Set(20, 1);
            Assert.Equal(20, (await a.Read()).Value);
            throw new InvalidOperationException();
        }));
        Assert.Equal(15, (await a.Read()).Value);
        Assert.Equal(10, (await b.Read()).Value);
        await a.Reset(1);
        Assert.Equal(new SettingValue<int>(10, 2, false), await a.Read());
        await Assert.ThrowsAsync<StaleSettingException>(() => a.Set(30, 1));
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~SettingsGuideTest
```

Tenant one sees 15 after rollback. Tenant two still sees 10. Reset yields the fallback, revision 2 and an override flag of false.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Settings`. The linked declarations include implementation details and any additional members.

<a name="api-settingvalue-t"></a>

### [`SettingValue<T>`](../src/DotBlaze.Settings/Setting.cs)

```text
SettingValue<T>(T Value, long Revision, bool Overridden)
```

<a name="api-stalesettingexception"></a>

### [`StaleSettingException`](../src/DotBlaze.Settings/Setting.cs)

```text
StaleSettingException()
```

<a name="api-setting-t"></a>

### [`Setting<T>`](../src/DotBlaze.Settings/Setting.cs)

```text
Setting(string key, T fallback, Func<T, bool>? valid = null, string scope = "application")
Task<SettingValue<T>> Read()
Task<SettingValue<T>> Read(bool recoverInvalid)
Task<SettingValue<T>> ReadFresh()
Task Set(T value, long revision)
Task Reset(long revision)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Stale revision.** Fetch a fresh value and ask the caller to reconcile it. Revision zero only represents a new setting.
- **Invalid fallback.** Run the same validation on the default as on the submitted value. Plan a data migration before changing the stored type.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/WorkspaceTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~WorkspaceTest.Settings_reject
```

[Workspaces](workspaces.md) · [Versioned snapshots](revision.md)
