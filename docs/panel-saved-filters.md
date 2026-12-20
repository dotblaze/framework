# Private table views

Persist a private combination of search, sort, filters and visible columns. Detect a stale tab before it can delete another edit.

[DotBlaze.Panel.SavedFilters](../src/DotBlaze.Panel.SavedFilters) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.Panel.SavedFilters
```

Direct project dependencies include [DotBlaze.Panel](../src/DotBlaze.Panel), [DotBlaze.Settings](../src/DotBlaze.Settings). Keep their versions aligned with the host.

Apply the Settings migration and chain `.Plugin(new DotBlaze.Panel.SavedFilters.SavedFiltersPlugin())` in the panel definition. [AdminPanelProvider](../samples/SampleApp/app/Providers/Panel/AdminPanelProvider.cs) supplies the posts resource used here.

<a name="usage"></a>

## Integration steps

1. Use the resource column and filter identifiers, including the exact case. Set the name and current state before calling `ChangeView`.
2. Save a view and mark it as the default. Mount another resource page for the same user to test restoration across page loads.
3. Keep the older page open while creating a copy. A conflicting mutation should prompt a reload. Reset clears the working state. Reapply current authorization to every query.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/PanelSavedFiltersGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) runs the SampleApp host. Leave its providers and routes enabled.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Panel.Contracts;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class PanelSavedFiltersGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Exercise()
    {
        var owner = await app.SignUp("views@teams.test");
        var other = await app.SignUp("other@teams.test");
        var panel = await LiveDriver.Find(owner, "/admin/posts", "panel::resource-page");
        (await panel.Set(new { ViewName = "My view", Search = "Welcome", Sort = "Title", Descending = true,
            FilterValues = new Dictionary<string, string> { ["WithCover"] = "1" }, ToggledColumns = new[] { "Body" } },
            ("ChangeView", ["save"]))).EnsureSuccessStatusCode();
        Assert.Contains("My view", panel.Html);
        (await panel.Call("ChangeView", "default")).EnsureSuccessStatusCode();
        var reloaded = await LiveDriver.Find(owner, "/admin/posts", "panel::resource-page");
        Assert.Equal("Welcome", (string?)reloaded.Data["Search"]);
        Assert.Equal("Title", (string?)reloaded.Data["Sort"]);
        Assert.Equal("1", (string?)reloaded.Data["FilterValues"]!["WithCover"]);
        Assert.Equal("Body", (string?)reloaded.Data["ToggledColumns"]![0]);
        var stale = await LiveDriver.Find(owner, "/admin/posts", "panel::resource-page");
        (await reloaded.Set(new { ViewName = "Copy" }, ("ChangeView", ["save"]))).EnsureSuccessStatusCode();
        Assert.Contains("Copy", reloaded.Html);
        (await stale.Call("ChangeView", "delete")).EnsureSuccessStatusCode();
        Assert.Contains("Views changed", stale.Html);
        (await reloaded.Call("ChangeView", "reset")).EnsureSuccessStatusCode();
        Assert.Equal("", (string?)reloaded.Data["Search"]);
    }
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~PanelSavedFiltersGuideTest
```

The default restores Welcome, the Title sort, WithCover filter and Body column preference. A stale deletion reports Views changed. Reset clears the search.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Panel.SavedFilters`. The linked declarations include implementation details and any additional members.

<a name="api-savedfiltersplugin"></a>

### [`SavedFiltersPlugin`](../src/DotBlaze.Panel.SavedFilters/SavedFiltersPlugin.cs)

```text
string GetId()
Task<(SavedFilterSet, long)> Read(FilterOwner owner)
Task<bool> Save(FilterOwner owner, SavedFilterSet set, long revision)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Filter missing.** Check that the resource still declares the stored filter. Plan how renamed fields affect existing views.
- **A view looks different under another account.** Inspect the panel, tenant, resource and actor used to scope the settings. Do not transfer private state automatically.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/WorkspaceTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~WorkspaceTest.Saved_views
```

[Typed settings and revisions](settings.md) · [Panel tables](panel-tables.md)
