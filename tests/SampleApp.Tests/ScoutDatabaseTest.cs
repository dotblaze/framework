using DotBlaze;
using DotBlaze.Scout;
using Microsoft.Extensions.DependencyInjection;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class ScoutDatabaseTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Refresh_recreates_the_search_index()
    {
        var index = new DatabaseIndex("refresh");
        await app.Run(() => index.Save(new(1, 4, "Catalog")));
        await app.RefreshDatabase();
        await app.Run(async () =>
        {
            Assert.Empty(await index.Match(4, "Catalog"));
            await index.Save(new(2, 4, "Catalog"));
            Assert.Equal(2L, Assert.Single(await index.Match(4, "Catalog")));
            if (DB.Connection().Dialect == "sqlite")
            {
                var migrator = ServiceScope.Current.GetRequiredService<Migrator>();
                Assert.Contains("2026_12_30_000001_create_scout_entries", await migrator.Rollback());
                Assert.Empty(await DB.Select("SELECT name FROM sqlite_master WHERE name LIKE 'scout_%'"));
                await migrator.Migrate();
                Assert.Empty(await index.Match(4, "Catalog"));
            }
        });
    }

    [Fact]
    public Task Database_index_isolates_records_and_tracks_committed_changes() => app.Run(async () =>
    {
        var notes = new DatabaseIndex("notes");
        var posts = new DatabaseIndex("posts");
        var search = new Search<long>(notes, 1, (_, ids) => Task.FromResult<IReadOnlyList<long>>(ids));
        await posts.Save(new(7, 1, "Invoice"));
        await notes.Save(new(7, 2, "Invoice"));
        await Assert.ThrowsAsync<IOException>(() => DB.Transaction(async () =>
        {
            await search.Sync(7, "Invoice");
            throw new IOException();
        }));
        Assert.Empty(await search.Find("invoice"));
        await DB.Transaction(() => search.Sync(7, "Invoice"));
        Assert.Equal(7L, Assert.Single(await search.Find("invoice")));
        Assert.Empty(await search.Find("  "));
        Assert.Empty(await search.Find("absent\" OR \"missing"));
        await notes.SaveBatch([new(7, 1, "Draft"), new(7, 1, "Approved")], default);
        Assert.Empty(await search.Find("invoice"));
        Assert.Equal(7L, Assert.Single(await search.Find("approved")));
        await search.Sync(7, null);
        Assert.Empty(await search.Find("approved"));
        Assert.Equal(7L, Assert.Single(await notes.Match(2, "invoice")));
        Assert.Equal(7L, Assert.Single(await posts.Match(1, "invoice")));
    });

    [Fact]
    public Task Database_batches_handle_cancellation_and_repeated_imports() => app.Run(async () =>
    {
        var index = new DatabaseIndex("catalog");
        var batch = Enumerable.Range(1, 501).Select(i => new Entry(i, 5, "Catalog")).ToArray();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => index.SaveBatch(batch, new(true)));
        Assert.Empty(await index.Match(5, "catalog"));
        await index.SaveBatch(batch, default);
        await index.SaveBatch(batch, default);
        Assert.Equal(batch.Select(e => e.Id), await index.Match(5, "Catalog"));
        var last = await index.MatchPage(5, "Catalog", new(6, 100));
        Assert.Equal(501, last.Total);
        Assert.Equal(501, Assert.Single(last.Items));
        Assert.False(last.HasMore);
        Assert.Empty((await index.MatchPage(6, "Catalog", new(1, 10))).Items);
    });
}
