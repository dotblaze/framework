# Translation overrides

Let translators override file-based messages and reset them without losing placeholder validation.

[DotBlaze.LocalizationManager](../src/DotBlaze.LocalizationManager) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [API reference](#api)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

Target .NET 10 and use the same DotBlaze 1.5.x version for all first-party packages. In an application that does not yet reference this package, run the following from its project directory.

```shell
dotnet add package DotBlaze.LocalizationManager
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.LocalizationManager/DotBlaze.LocalizationManager.csproj
```

Direct project dependencies include [DotBlaze.Settings](../src/DotBlaze.Settings). Keep their versions aligned with the host.

Migrate Settings. Load flat JSON dictionaries for the source language and target locale. Keep locale names stable because the override scope is derived from the locale.

For a new host, review the [migration setup](migrations.md) and run `dotblaze migrate` (SDK fallback `dotnet run -- migrate`) against a development database. The test host prepares its own schema.

<a name="usage"></a>

## Integration steps

1. Use `Catalog.FromJson` to read streams. Inspect `Missing` for keys absent from the localized file and `Resolve` for the effective value.
2. Compare placeholder names and counts. Save the override with the editor revision. Re-read the effective value before displaying success.
3. Export to a new stream and rewind before importing it elsewhere. Reset uses the current revision and falls back to the original file. The linked worker test exercises independent application scopes.

Keys are case-sensitive. `First Name` and `first name` have independent overrides. JSON export preserves the original spelling, spaces and Unicode characters. Existing keys that fit Settings keep their `lang.` names. Other keys use a stable `lang-key.` prefix and a SHA-256 digest of the exact UTF-8 key. No data migration is needed. Import rejects null translations in either file.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/LocalizationManagerGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.LocalizationManager;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class LocalizationManagerGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        var catalog = new Catalog("id", new Dictionary<string, string> { ["hello"] = "Hello :name" }, new Dictionary<string, string>());
        var entry = catalog.Entry("hello");
        Assert.Throws<ArgumentException>(() => { _ = entry.Set("Halo", 0); });
        await entry.Set("Halo :name", 0);
        Assert.Equal("Halo :name", (await entry.Read()).Value);
        using var exported = new MemoryStream();
        await catalog.ExportJson(exported);
        exported.Position = 0;
        using var defaults = new MemoryStream("{\"hello\":\"Hello :name\"}"u8.ToArray());
        var synced = await Catalog.FromJson("id2", defaults, exported);
        Assert.Equal("Halo :name", (await synced.Entry("hello").Read()).Value);
        await entry.Reset(1);
        Assert.Equal("Hello :name", (await entry.Read()).Value);
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~LocalizationManagerGuideTest
```

The incomplete translation is rejected. The Indonesian value survives the export and import. Reset restores the original greeting.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.LocalizationManager`. The linked declarations include implementation details and any additional members.

<a name="api-catalog"></a>

### [`Catalog`](../src/DotBlaze.LocalizationManager/LocalizationManager.cs)

```text
Catalog(string locale, IReadOnlyDictionary<string, string> fallback, IReadOnlyDictionary<string, string> translations)
Task<Catalog> FromJson(string locale, Stream defaults, Stream localized)
Task ExportJson(Stream output)
Task<SettingValue<string>> Resolve(string key)
Setting<string> Entry(string key)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **A valid-looking edit fails.** Preserve each named token such as `:name` or `{name}`, including repeated tokens.
- **Worker still shows a previous value.** Check the locale and key, resolve in a fresh scope and confirm the update committed. Do not cache a resolved string forever.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/OperationsTest.Acceptance.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~OperationsTest.Catalog_
```

[Typed settings and revisions](settings.md) · [Localization](localization.md)
