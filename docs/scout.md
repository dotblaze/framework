# Scout

- [Setup](#setup)
- [Search a note in memory](#complete-example)
- [Synchronize changes](#sync)
- [Import existing records](#import)
- [Connect to Meilisearch](#meilisearch)
- [Verify the integration](#testing)

[DotBlaze.Scout](../src/DotBlaze.Scout/Scout.cs) finds candidate IDs in a search index. Your application loads the matching records and decides which ones the current user can read. This lets a permission change take effect even while an older entry remains in the index.

<a name="setup"></a>

## Setup

Scout is a [local preview](package-directory.md#local-previews) for .NET 10. Use matching builds of DotBlaze and DotBlaze.Scout. [SampleApp](../samples/SampleApp/SampleApp.csproj) already references the project. For another application in this checkout, run the following from the repository root, replacing the application path.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Scout/DotBlaze.Scout.csproj
```

Choose one index per kind of record. An entry has an ID, a numeric tenant ID and searchable text. Two different record types with the same tenant and ID would overwrite each other in a shared index.

| Driver | When to use it | Behavior |
|---|---|---|
| `MemoryIndex` | Tests and single-process demos | Matches case-insensitive substrings in any order. Data disappears when the instance is discarded. |
| `MeiliIndex` | Applications sharing a Meilisearch service | Sends the query and tenant filter to a configured index. The server controls matching, ranking and the default result limit. |

Reuse the index across reads and writes. Create a `Search<T>` for the authorized tenant and current reader. Keep request-specific identities out of shared services. Scout requires no database migration of its own. Run `Sync` and `Import` inside a DotBlaze application scope so they can use the default database connection.

<a name="complete-example"></a>

## Search a note in memory

Add the following file as `tests/SampleApp.Tests/ScoutExampleTest.cs` in this checkout. It uses the existing [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) with its default disposable SQLite database. The note and permission flag stand in for a database row and its access policy. No search server is needed.

```csharp
using DotBlaze;
using DotBlaze.Scout;
using Xunit;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class ScoutExampleTest(BlogApp app) : IClassFixture<BlogApp>
{
    sealed record Note(long Id, long Tenant, string Title);

    [Fact]
    public Task Search_checks_current_access() => app.Run(async () =>
    {
        var index = new MemoryIndex();
        var note = new Note(7, 1, "Invoice for June");
        var canRead = true;

        Task<IReadOnlyList<Note>> Reload(long tenant, long[] ids)
        {
            bool visible = canRead && note.Tenant == tenant && ids.Contains(note.Id);
            return Task.FromResult<IReadOnlyList<Note>>(visible ? [note] : []);
        }

        var search = new Search<Note>(index, note.Tenant, Reload);
        await DB.Transaction(async () =>
        {
            await search.Sync(note.Id, note.Title);
            Assert.Empty(await search.Find("invoice"));
        });

        Assert.Equal(note, Assert.Single(await search.Find("invoice")));
        Assert.Empty(await index.Match(2, "invoice"));

        canRead = false;
        Assert.Empty(await search.Find("invoice"));
        Assert.Single(await index.Match(1, "invoice"));

        await search.Sync(note.Id, null);
        Assert.Empty(await index.Match(1, "invoice"));
    });
}
```

Run the test from the repository root.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~ScoutExampleTest
```

The note appears after commit and stays hidden from tenant 2. When access is revoked, `Find` returns no notes even though `Match` still finds the ID. The last assertion checks that passing `null` removes the entry.

In an application, resolve the [tenant](workspaces.md#tenancy) from the authorized request. In `Reload`, query the database for the supplied IDs within that tenant, exclude deleted records and enforce the reader's [policy](authorization.md). Return an empty list for an empty ID array. To preserve search ranking, arrange the authorized rows in the order of the supplied IDs. `Find` returns the callback's result in the order you supply.

<a name="sync"></a>

## Synchronize changes

Call `Sync` explicitly when saving a model. Scout does not register model observers. Index only text you intend to make searchable.

| Change | Call inside the write transaction |
|---|---|
| Create or update a note | `await search.Sync(note.Id, note.Title);` |
| Delete a note or withdraw it from search | `await search.Sync(note.Id, null);` |
| Move a note between tenants | Remove the old tenant's entry and sync the new tenant's entry using separate search instances. |

Only `null` removes an entry. An empty string saves an entry with empty text. Validate search terms before calling `Find`. An empty query matches every entry for the tenant in `MemoryIndex`.

`Sync` uses [DB.AfterCommit](../src/DotBlaze/Database/DB.cs). Inside `DB.Transaction`, the index write waits for the outer transaction to commit. Rollback discards the callback. Outside a transaction, the write runs immediately. A failed index write after commit leaves the database change in place. Retry using the current database state or schedule a repair through a [queue](queues.md).

<a name="import"></a>

## Import existing records

`Import` consumes an `IAsyncEnumerable<Entry>` and skips entries from other tenants. To try this method-body excerpt, insert it immediately before `canRead = false;` in the test above.

```csharp
static async IAsyncEnumerable<Entry> Rows()
{
    await Task.Yield();
    yield return new Entry(8, 1, "June receipt");
    yield return new Entry(9, 2, "July receipt");
}

await search.Import(Rows(), batchSize: 500, token: CancellationToken.None);
Assert.Equal(8L, Assert.Single(await index.Match(1, "receipt")));
Assert.Empty(await index.Match(2, "receipt"));
```

The default batch size is 500. Values outside 1 through 1,000 throw `ArgumentOutOfRangeException`. Pass a cancellation token to stop enumeration. Batches already written can remain in the index. Importing the same keys again updates them. Remove obsolete keys separately because an import only writes the entries it receives.

For large imports, stream rows outside a single long transaction. Otherwise, `DB.AfterCommit` retains each batch until commit.

<a name="meilisearch"></a>

## Connect to Meilisearch

1. Create a Meilisearch index named `notes` with primary key `key`. Scout builds this field from the tenant and record ID. Note 7 in tenant 1 has key `1_7`.
2. Add `tenant` to the index's filterable attributes. Wait for the settings task to succeed before querying. The [local integration test](../tests/SampleApp.Tests/ReleaseTest.cs) shows the HTTP requests for a fresh index.
3. Configure a new, unused `HttpClient` with the index URL **including the trailing slash**. The adapter uses relative paths such as `documents` and `search`. Obtain credentials from server-side configuration.

The following helper targets a local service. Use your service's HTTPS URL for a remote deployment. Keep the client alive while the index is in use.

```csharp
using DotBlaze.Scout;
using System.Net.Http.Headers;

public static class NoteIndex
{
    public static MeiliIndex Create(HttpClient client, string apiKey)
    {
        client.BaseAddress = new Uri("http://127.0.0.1:7700/indexes/notes/");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", apiKey);
        return new MeiliIndex(client);
    }
}
```

In the application, pass the result of `NoteIndex.Create(client, apiKey)` as the first argument to `Search<T>`. The same reload callback and tenant checks apply. The adapter submits writes and checks the HTTP response. Indexing tasks can still be pending when `Sync` returns. Wait for those tasks before asserting that a change is searchable.

<a name="testing"></a>

## Verify the integration

The following repository tests run without adding the example file. They cover [rollback and permission changes](../tests/SampleApp.Tests/OperationsTest.Packages.cs) and [batch import](../tests/SampleApp.Tests/BackendTest.cs) using `MemoryIndex`.

```shell
dotnet test tests/SampleApp.Tests --filter "FullyQualifiedName~Rollback_search_reauthorization_and_conversion_retry|FullyQualifiedName~Reindex_large_tenant_in_batches"
```

For the optional integration test, use a disposable Meilisearch service bound to loopback that accepts requests without credentials. Set `DBZ_MEILI_URL` to the **service root**. The test creates its own uniquely named index, configures the tenant filter, submits 500 records in a batch, checks tenant isolation and deletion, then requests index cleanup.

```powershell
$env:DBZ_MEILI_URL = "http://127.0.0.1:7700/"
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~ReleaseTest.Optional_local_index
```

Without `DBZ_MEILI_URL`, this test returns immediately. A passing result in that case tells you nothing about connectivity.
