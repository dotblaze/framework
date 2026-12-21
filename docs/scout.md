# Scout

- [Setup](#setup)
- [Search a note in memory](#complete-example)
- [Synchronize changes](#sync)
- [Import existing records](#import)
- [Search the application database](#database)
- [Configure remote search indexes](#remote-drivers)
    - [Typesense](#typesense)
    - [Algolia](#algolia)
    - [Elasticsearch and OpenSearch](#elasticsearch-opensearch)
- [Connect to Meilisearch](#meilisearch)
- [Verify the integration](#testing)

[DotBlaze.Scout](../src/DotBlaze.Scout/Scout.cs) finds candidate IDs in a search index. Your application loads the matching records and decides which ones the current user can read. This lets a permission change take effect even while an older entry remains in the index.

<a name="setup"></a>

## Setup

Scout targets .NET 10. Use matching builds of DotBlaze and DotBlaze.Scout. [SampleApp](../samples/SampleApp/SampleApp.csproj) already references the project. For another application in this checkout, run the following from the repository root, replacing the application path.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Scout/DotBlaze.Scout.csproj
```

Choose one index per kind of record. An entry has an ID, a numeric tenant ID and searchable text. Two different record types with the same tenant and ID would overwrite each other in a shared index.

| Driver | When to use it | Behavior |
|---|---|---|
| `MemoryIndex` | Tests and single-process demos | Matches case-insensitive substrings in any order. Data disappears when the instance is discarded. |
| [`DatabaseIndex`](#database) | Search on the default SQL connection | Stores text in a shared table scoped by index name and tenant. |
| [`TypesenseIndex`](#typesense) | Typesense collections | Uses document imports and exact tenant filters. |
| [`AlgoliaIndex`](#algolia) | Hosted Algolia indexes | Writes batches with stable object IDs and filters by tenant facet. |
| [`ElasticsearchIndex`](#elasticsearch-opensearch) | Elasticsearch clusters | Uses bulk indexing and filtered match queries. |
| [`OpenSearchIndex`](#elasticsearch-opensearch) | OpenSearch clusters | Uses the same mapping and query format as Elasticsearch. |
| `MeiliIndex` | Applications sharing a Meilisearch service | Sends the query and tenant filter to a configured index. The server controls matching, ranking and the default result limit. |

Reuse the index across reads and writes. Create a `Search<T>` for the authorized tenant and current reader. Keep request-specific identities out of shared services. Only `DatabaseIndex` requires a Scout migration. Run `Sync` and `Import` inside a DotBlaze application scope so they can use the default database connection.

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

<a name="database"></a>

## Search the application database

Use [DatabaseIndex](../src/DotBlaze.Scout/DatabaseIndex.cs) to store a searchable copy of selected text on the default database connection. SampleApp includes [CreateScoutEntries](../samples/SampleApp/database/migrations/CreateScoutEntries.cs). In another host, add one migration with the following methods, then run `dotblaze migrate` in the application directory.

```csharp
using DotBlaze;
using DotBlaze.Scout;

[Migration("2026_12_30_000001_create_scout_entries")]
public sealed class CreateScoutEntries : Migration
{
    public override void Up() => DatabaseIndex.CreateTable();
    public override void Down() => DatabaseIndex.DropTable();
}
```

Replace `var index = new MemoryIndex();` in the [example](#complete-example) with `var index = new DatabaseIndex("notes");`. All logical indexes share `scout_entries`. Use a distinct lowercase name for each kind of record. Start with a letter and use up to 63 letters, digits, underscores or hyphens. Rolling back this migration removes every logical index in the table. Reimport from your application records after recreating it.

| Connection | How text matches |
|---|---|
| SQLite | [FTS5](https://www.sqlite.org/fts5.html) with triggers for inserts, updates and deletes. Each whitespace-separated term is quoted and all terms must match. The SQLite build must include FTS5. |
| PostgreSQL | GIN index and [plain text queries](https://www.postgresql.org/docs/current/textsearch-controls.html) with the `simple` configuration. |
| MySQL | [FULLTEXT natural language search](https://dev.mysql.com/doc/refman/8.4/en/fulltext-natural-language.html). Server stopwords and minimum word length affect matches. |
| SQL Server and Oracle | Case-insensitive substring search with `CHARINDEX` or `INSTR`. These paths scan the scoped text without a native full-text index. |

Blank queries return no IDs. Matches are ordered by ascending record ID. An import batch updates existing keys in a transaction. When a key occurs twice in a batch, the last entry wins.

<a name="remote-drivers"></a>

## Configure remote search indexes

Create the index or collection before writing. Give each driver its own `HttpClient` with a base address ending in a slash. Use a trusted server-side endpoint, HTTPS for remote connections and credentials restricted to the intended index. Disable automatic redirects when using custom credential headers.

These drivers store note 7 in tenant 1 with the document key `1_7` and a string field `tenant` equal to `t1`. The prefix keeps large numeric tenant IDs intact. The adapters filter by this field and check both the field and document key on returned hits. Continue to authorize the records in `Reload`. The existing `Find` and `Match` calls keep the provider's default result limit.

### Paginate results

```csharp
var page = await search.Paginate("invoice", page: 2, perPage: 20);
var visible = page.Items;
var showNext = page.HasMore;
```

Pages start at 1. A page contains 1 to 100 requested hits. `Page`, `PerPage`, `Total` and `HasMore` describe the tenant-filtered index query. The provider's total may be approximate and may include records removed by the authorization callback. Only return reloaded records to users. Avoid exposing search counts where visibility depends on additional permissions.

Meilisearch, Algolia, Typesense, Elasticsearch and OpenSearch request the page on the server. Provider limits on deep pages still apply. The database adapter counts matching rows and loads one page ordered by record ID. `IIndex.MatchPage` defaults to slicing the result of `Match` for memory and custom indexes. Implement it on a custom remote index if `Match` returns a limited set. Pass a cancellation token to `Paginate` to cancel remote requests.

<a name="typesense"></a>

### Typesense

Create a collection named `notes` with this schema. The adapter sends the composite key as the built-in `id`.

```json
{
  "name": "notes",
  "fields": [
    { "name": "tenant", "type": "string", "facet": true },
    { "name": "text", "type": "string" }
  ]
}
```

Set `BaseAddress` to `https://search.example.com/collections/notes/` and supply the `X-TYPESENSE-API-KEY` header. Pass `new TypesenseIndex(client)` to `Search<T>`. The adapter searches `text` and upserts documents using the [JSON Lines import endpoint](https://typesense.org/docs/29.0/api/documents.html). A successful HTTP status can contain failed rows. Scout throws `InvalidDataException` for rejected or missing results. Successful rows may already be searchable.

<a name="algolia"></a>

### Algolia

Create a `notes` index. Set `searchableAttributes` to `["text"]` and `attributesForFaceting` to `["filterOnly(tenant)"]`. Allow the search response to include `tenant` and `objectID`. The adapter assigns a stable `objectID` for each [batch write](https://www.algolia.com/doc/rest-api/search/batch) and sends the tenant filter with each [query](https://www.algolia.com/doc/rest-api/search/search-single-index).

```csharp
using DotBlaze.Scout;

public static class AlgoliaNotes
{
    public static AlgoliaIndex Create(HttpClient client, string appId, string apiKey)
    {
        client.BaseAddress = new Uri($"https://{appId}.algolia.net/1/indexes/notes/");
        client.DefaultRequestHeaders.Add("X-Algolia-Application-Id", appId);
        client.DefaultRequestHeaders.Add("X-Algolia-API-Key", apiKey);
        return new AlgoliaIndex(client);
    }
}
```

Keep write credentials on the server. Scout checks the returned task ID and the list of object IDs against the batch. Acknowledgement means Algolia accepted the write. Allow time for indexing before verifying changes.

<a name="elasticsearch-opensearch"></a>

### Elasticsearch and OpenSearch

Create an index named `notes` using the following mapping and keep `_source` enabled.

```json
{
  "mappings": {
    "properties": {
      "tenant": { "type": "keyword" },
      "text": { "type": "text" }
    }
  }
}
```

Set the authenticated client's base address to `https://search.example.com/notes/`. Pass `new ElasticsearchIndex(client)` or `new OpenSearchIndex(client)` to `Search<T>`. Both use a term filter on `tenant` and a match query on `text`. The [Elasticsearch](https://www.elastic.co/docs/api/doc/elasticsearch/operation/operation-bulk) and [OpenSearch](https://docs.opensearch.org/latest/api-reference/document-apis/bulk/) bulk APIs report failures within the response. Scout checks for errors and missing acknowledgements. A write becomes searchable after an index refresh. The [integration tests](../tests/SampleApp.Tests/ScoutRemoteTest.cs) request a refresh before checking results.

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

Run the [database tests](../tests/SampleApp.Tests/ScoutDatabaseTest.cs) and [HTTP contract tests](../tests/SampleApp.Tests/ScoutRemoteTest.cs) from the repository root.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~Scout
```

The HTTP tests simulate provider responses. To run the additional local tests, point `DBZ_TYPESENSE_URL`, `DBZ_ELASTICSEARCH_URL` or `DBZ_OPENSEARCH_URL` at the corresponding disposable loopback service root. Set `DBZ_TYPESENSE_KEY` for Typesense. The two cluster tests expect a local endpoint without authentication. Each test creates and removes a randomly named index or collection. Unconfigured services are skipped.

The following repository tests run without adding the example file. They cover [rollback and permission changes](../tests/SampleApp.Tests/OperationsTest.Packages.cs) and [batch import](../tests/SampleApp.Tests/BackendTest.cs) using `MemoryIndex`.

```shell
dotnet test tests/SampleApp.Tests --filter "FullyQualifiedName~Rollback_search_reauthorization_and_conversion_retry|FullyQualifiedName~Reindex_large_tenant_in_batches"
```

For the optional integration test, use a disposable Meilisearch service bound to loopback that accepts requests without credentials. Set `DBZ_MEILI_URL` to the **service root**. The test creates its own uniquely named index, configures the tenant filter, submits 500 records in a batch, checks tenant isolation and deletion, then requests index cleanup.

```powershell
$env:DBZ_MEILI_URL = "http://127.0.0.1:7700/"
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~ReleaseTest.Optional_local_index
```

Without `DBZ_MEILI_URL`, the test returns immediately. Set the variable when checking connectivity.

For hosted Algolia, configure the [tenant facet](#algolia) on a disposable index and follow the [opt-in provider check](integration-checks.md#providers). The test waits for indexing, verifies updates and tenant isolation, then removes both records.
