# Editable data grids

Edit a bounded window of rows and reject an entire paste when a row is stale. The browser requests only the visible window.

[DotBlaze.DataGrid](../src/DotBlaze.DataGrid) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [Edit two inbox rows in one request](#integration)
- [API reference](#api)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

This package is a [local preview](package-directory.md#local-previews). Use a feed containing matching builds. Target .NET 10 and the DotBlaze 1.5.x line used in this checkout. In an application that does not yet reference this package, run the following from its project directory.

```shell
dotnet add package DotBlaze.DataGrid
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.DataGrid/DotBlaze.DataGrid.csproj
```

Supply a stable ordered query and an authorized compare-and-swap callback. The fixture reuses an isolated Settings row as stock data. Replace it with a domain table containing an ID, tenant, revision and editable fields.

For a new host, review the [migration setup](migrations.md) and run `dotblaze migrate` (SDK fallback `dotnet run -- migrate`) against a development database. The test host prepares its own schema.

<a name="usage"></a>

## Integration steps

1. Use `Window` with a nonnegative offset and size 1–200. For a browser host, connect [mountGrid](../src/DotBlaze.DataGrid/grid.js) to a scoped read endpoint. Include the row revision in every response.
2. Whitelist editable column names and validate each value on the server. The update predicate must include scope, ID and original revision. Return true only when exactly one authorized row changed.
3. Catch `RowConflictException` and show its row ID with a reload action. Keep the unsaved edit available for review. The [browser test](../tests/Browser/operations.e2e.js) also exercises 10,000 virtualized rows.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/DataGridGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.DataGrid;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class DataGridGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        var table = DB.Table("app_settings");
        var id = await table.InsertGetId(new { scope_key = "grid", setting_key = "stock", payload = "1", revision = 1L });
        var dbGrid = new Grid<long>(async (offset, size) =>
            (await DB.Table("app_settings").Where("scope_key", "grid").OrderBy("id").Offset(offset).Limit(size).Pluck("id"))
                .Select(x => Convert.ToInt64(x)).ToArray(),
            new Dictionary<string, Func<string, bool>> { ["qty"] = x => int.TryParse(x, out _) },
            async edit => await DB.Table("app_settings").Where("scope_key", "grid").Where("id", edit.Id)
                .Where("revision", edit.Revision).Update(new { revision = edit.Revision + 1, payload = edit.Values["qty"] }) == 1);
        Assert.Equal(id, Assert.Single(await dbGrid.Window(0, 20)));
        await dbGrid.Paste([new(id, 1, new() { ["qty"] = "5" })]);
        await Assert.ThrowsAsync<RowConflictException>(() => dbGrid.Paste([new(id, 1, new() { ["qty"] = "6" })]));
        await Assert.ThrowsAsync<RowConflictException>(() => dbGrid.Paste([new(id, 2, new() { ["qty"] = "9" }),
            new(-1, 1, new() { ["qty"] = "4" })]));
        Assert.Equal("5", await DB.Table("app_settings").Where("id", id).Value("payload"));
        var grid = new Grid<int>((offset, count) => Task.FromResult<IReadOnlyList<int>>(Enumerable.Range(1, 10000)
            .Skip(offset).Take(count).ToArray()), new Dictionary<string, Func<string, bool>> { ["qty"] = x => int.TryParse(x, out _) },
            row => Task.FromResult(row.Revision == 1));
        Assert.Equal(30, (await grid.Window(5000, 30)).Count);
        await Assert.ThrowsAsync<ArgumentException>(() => grid.Paste([new(1, 1, new() { ["id"] = "2" })]));
        await Assert.ThrowsAsync<RowConflictException>(() => grid.Paste([new(1, 2, new() { ["qty"] = "2" })]));
        Assert.Throws<InvalidOperationException>(() => Grid<int>.Sum("a", new Dictionary<string, decimal>(),
            new Dictionary<string, string[]> { ["a"] = ["b"], ["b"] = ["a"] }));
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~DataGridGuideTest
```

A successful paste changes the stock value to 5. Reusing revision 1 fails. A missing second row rolls the first update back. An attempt to edit the locked ID and a cyclic formula both fail.

<a name="integration"></a>

## Edit two inbox rows in one request

The [SampleApp routes](../samples/SampleApp/routes/web.cs) are available in Development and Testing. Sign in as a verified team member. Prefix each path below with `/_tools/{teamId}` for that team. Follow the [client module](../samples/SampleApp/wwwroot/js/team-tools.js) to send the session cookie and `RequestVerificationToken` on writes. The [controller](../samples/SampleApp/app/Http/Controllers/ToolsController.cs) checks access on each request.

Sign in with `documents.review` and load `GET /grid?start=0&size=25`. The offset starts at zero and the page size must be between 1 and 200. Use the returned row IDs and revisions. For example, if rows 12 and 15 have revisions 3 and 1, send this array to `POST /grid`.

```json
[
  { "id": 12, "revision": 3, "values": { "note": "Check invoice" } },
  { "id": 15, "revision": 1, "values": { "note": "Ready" } }
]
```

Only `note` is editable here. A note over 200 characters or an attempt to change `answer` produces HTTP 422. Each update matches the server-resolved team, row ID and revision. A successful save increments the affected revisions, so reload the window before editing again.

To exercise a conflict, edit row 15 in another tab first. Submitting the original batch returns HTTP 409 with `rowId` set to 15. The transaction rolls back row 12 as well. Keep the unsaved notes separately while the user compares them with the latest values.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.DataGrid`. The linked declarations include implementation details and any additional members.

<a name="api-edit"></a>

### [`Edit`](../src/DotBlaze.DataGrid/DataGrid.cs)

```text
Edit(long Id, long Revision, Dictionary<string, string> Values)
```

<a name="api-rowconflictexception"></a>

### [`RowConflictException`](../src/DotBlaze.DataGrid/DataGrid.cs)

```text
RowConflictException(long rowId)
```

<a name="api-grid-t"></a>

### [`Grid<T>`](../src/DotBlaze.DataGrid/DataGrid.cs)

```text
Grid<T>(Func<int, int, Task<IReadOnlyList<T>>> authorizedPage, IReadOnlyDictionary<string, Func<string, bool>> editable, Func<Edit, Task<bool>> authorizedCompareAndSwap)
Task<IReadOnlyList<T>> Window(int start, int size)
Task Paste(Edit[] rows)
decimal Sum(string name, IReadOnlyDictionary<string, decimal> values, IReadOnlyDictionary<string, string[]> formulas)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Invalid batch.** Reject duplicate IDs, empty rows, more than 200 rows and fields outside the editable map.
- **Unexpected conflict.** Use a single conditional update instead of reading the revision and updating later. Reload only rows that are still visible.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/OperationsTest.Packages.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~OperationsTest.Automation_and_grid
```

[Versioned forms and answers](form-builder.md) · [Operations](operations.md)
