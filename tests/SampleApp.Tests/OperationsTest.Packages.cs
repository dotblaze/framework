using DotBlaze;
using DotBlaze.Backup;
using DotBlaze.DataGrid;
using DotBlaze.FormBuilder;
using DotBlaze.LocalizationManager;
using DotBlaze.MediaLibrary;
using DotBlaze.Pennant;
using DotBlaze.Scout;
using DotBlaze.Sitemap;
using Microsoft.Data.Sqlite;
using System.Xml.Linq;

namespace SampleApp.Tests;

public sealed partial class OperationsTest
{
    [Fact]
    public async Task Rollback_search_reauthorization_and_conversion_retry()
    {
        await app.Run(async () =>
        {
            var visible = true;
            var index = new MemoryIndex();
            var search = new Search<long>(index, 1, (_, ids) => Task.FromResult<IReadOnlyList<long>>(visible ? ids : []));
            await Assert.ThrowsAsync<IOException>(() => DB.Transaction(async () =>
            {
                await search.Sync(1, "draft");
                throw new IOException();
            }));
            Assert.Empty(await search.Find("draft"));
            await search.Sync(1, "final");
            await search.Sync(1, "final");
            Assert.Single(await search.Find("final"));
            visible = false;
            Assert.Empty(await search.Find("final"));
            Assert.Empty(await index.Match(2, "final"));
            var disk = Storage.Fake();
            var media = new Library("two", disk, _ => Task.FromResult(true));
            var calls = 0;
            Task<Stream> Resize(Stream _) { calls++; return Task.FromResult<Stream>(new MemoryStream([2])); }
            var id = await media.Attach("post", "cover", "photo", new MemoryStream([1]), enqueue: key => media.Convert(key, Resize));
            await media.Convert(id, Resize);
            Assert.Equal(1, calls);
            var denied = new Library("two", disk, _ => Task.FromResult(false));
            await Assert.ThrowsAsync<AuthorizationException>(() => denied.Open(id));
            await Assert.ThrowsAsync<AuthorizationException>(() => denied.OpenThumbnail(id));
            var original = Assert.Single(await media.List("post", "cover"));
            await DB.Table("private_media").Insert(new { tenant = "two", subject = "other", collection = "cover",
                filename = "photo", location = original.Location, position = 0, thumbnail = "ready" });
            await media.Detach("post");
            await media.Purge(DateTimeOffset.UtcNow.AddDays(1));
            Assert.True(await disk.Exists(original.Location));
            Assert.True(await disk.Exists(original.Location + ".thumb"));
            await media.Detach("other");
            await media.Purge(DateTimeOffset.UtcNow.AddDays(1));
            Assert.Empty(await disk.Files("media"));
        });
    }

    [Fact]
    public async Task Flags_translations_and_versioned_forms()
    {
        await app.Run(async () =>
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
            var form = new Form("tenant", "ticket");
            await form.Publish([new("kind", "text", true), new("amount", "integer", true, "kind", "paid")], 0);
            await Assert.ThrowsAsync<ArgumentException>(() => form.Submit(1, new() { ["kind"] = "free", ["amount"] = "1" }, _ => Task.CompletedTask));
            var answer = await form.Submit(1, new() { ["kind"] = "free" }, _ => Task.CompletedTask);
            var response = await form.Store(1, new() { ["kind"] = "free" });
            await form.Publish([new("title", "text", true)], 1);
            Assert.Equal("free", (await form.Find(response))!.Values["kind"]);
            Assert.Null(await new Form("other", "ticket").Find(response));
            await Assert.ThrowsAsync<DotBlaze.Settings.StaleSettingException>(() => form.Store(1, new()));
            Assert.Equal(2, (await form.Read(answer.Revision)).Value.Length);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Form_names_and_immutable_versions_are_independent(bool dottedFirst) => app.Run(async () =>
    {
        var scope = dottedFirst ? "dotted-first" : "plain-first";
        var plain = new Form(scope, "ticket");
        var dotted = new Form(scope, "ticket.1");
        if (dottedFirst)
        {
            await dotted.Publish([new("other", "text", true)], 0);
            Assert.False((await plain.Read(1)).Overridden);
        }
        await plain.Publish([new("title", "text", true)], 0);
        var answer = await plain.Store(1, new() { ["title"] = "original" });
        if (!dottedFirst)
        {
            Assert.False((await dotted.Read()).Overridden);
            await Assert.ThrowsAsync<DotBlaze.Settings.StaleSettingException>(() => dotted.Store(1, new() { ["title"] = "wrong" }));
            await dotted.Publish([new("other", "text", true)], 0);
        }
        await dotted.Publish([new("changed", "text", true)], 1);
        await plain.Publish([new("next", "text", true)], 1);
        Assert.Equal("title", Assert.Single((await plain.Read((await plain.Find(answer))!.Revision)).Value).Name);
        Assert.Equal("other", Assert.Single((await dotted.Read(1)).Value).Name);
        Assert.Equal("changed", Assert.Single((await dotted.Read()).Value).Name);
    });

    [Fact]
    public Task Form_history_reports_the_requested_revision() => app.Run(async () =>
    {
        var form = new Form("history", "ticket");
        await form.Publish([new("first", "text", true)], 0);
        await form.Publish([new("second", "text", true)], 1);
        await form.Publish([new("third", "text", true)], 2);
        var second = await form.Read(2);
        Assert.Equal(2, second.Revision);
        Assert.Equal("second", Assert.Single(second.Value).Name);
        Assert.Equal(0, (await form.Read(4)).Revision);
    });

    [Theory]
    [InlineData(87)]
    [InlineData(88)]
    [InlineData(120)]
    [InlineData(122)]
    public Task Published_forms_can_store_answers_at_key_boundaries(int length) => app.Run(async () =>
    {
        var name = new string('a', length);
        var form = new Form("boundary", name);
        await form.Publish([new("title", "text", true)], 0);
        var id = await form.Store(1, new() { ["title"] = "submitted" });
        Assert.Equal("submitted", (await form.Find(id))!.Values["title"]);
        Assert.Null(await new Form("boundary", name[..^1] + "b").Find(id));
        Assert.Null(await new Form("other", name).Find(id));
        if (length == 87)
            Assert.True(await DB.Table("app_settings").Where("setting_key", $"answers.{name}.{id:N}").Exists());
        for (var n = 1; n < 10; n++) await form.Publish([new($"field{n}", "text", true)], n);
        Assert.Equal("title", Assert.Single((await form.Read(1)).Value).Name);
        Assert.Equal("field9", Assert.Single((await form.Read(10)).Value).Name);
    });

    [Fact]
    public Task Form_legacy_versions_and_numeric_names_survive_upgrade() => app.Run(async () =>
    {
        const string scope = "legacy-forms";
        Task Seed(string key, string field) => new DotBlaze.Settings.Setting<Field[]>("forms." + key, [], scope: scope)
            .Set([new(field, "text", true)], 0);
        await Seed("ticket", "original");
        await Seed("ticket.1", "original");
        await Seed("ticket.2", "separate");
        await Seed("ticket.2.1", "separate");
        await Seed("old", "first");
        await Seed("old.1", "first");
        await new DotBlaze.Settings.Setting<Field[]>("forms.old", [], scope: scope).Set([new("second", "text", true)], 1);
        await Seed("old.2", "second");
        var old = await new Form(scope, "old").Read(2);
        Assert.Equal(2, old.Revision);
        Assert.Equal("second", Assert.Single(old.Value).Name);
        var plain = new Form(scope, "ticket");
        var alias = new Form(scope, "ticket.1");
        var existing = new Form(scope, "ticket.2");
        Assert.False((await alias.Read()).Overridden);
        await Assert.ThrowsAsync<DotBlaze.Settings.StaleSettingException>(() => alias.Publish([new("bad", "text", true)], 1));
        await alias.Publish([new("new", "text", true)], 0);
        Assert.False((await plain.Read(2)).Overridden);
        await plain.Publish([new("next", "text", true)], 1);
        Assert.Equal("separate", Assert.Single((await existing.Read()).Value).Name);
        await existing.Publish([new("updated", "text", true)], 1);
        Assert.Equal("separate", Assert.Single((await existing.Read(1)).Value).Name);
        Assert.Equal("original", Assert.Single((await plain.Read(1)).Value).Name);
        Assert.Equal("next", Assert.Single((await plain.Read(2)).Value).Name);

        // A pre-upgrade collision already changed a supposedly immutable snapshot.
        await new DotBlaze.Settings.Setting<Field[]>("forms.ticket.1", [], scope: scope)
            .Set([new("overwritten", "text", true)], 1);
        await Assert.ThrowsAsync<InvalidDataException>(() => plain.Read(1));
        Assert.Equal("new", Assert.Single((await alias.Read()).Value).Name);
    });

    [Fact]
    public async Task Automation_and_grid_are_bounded()
    {
        await app.Run(async () =>
        {
            var calls = 0;
            var recipe = new DotBlaze.Automation.Recipe<int>("one", new DotBlaze.Automation.Step<int>("notify",
                id => id > 0, _ => { calls++; return Task.CompletedTask; }));
            Assert.Single(await recipe.Run("event", 1, true));
            Assert.Equal(0, calls);
            await recipe.Run("event", 1);
            await recipe.Run("event", 1);
            Assert.Equal(1, calls);
            var plan = new DotBlaze.Automation.Builder<int>("plan", "ticket",
                new Dictionary<string, DotBlaze.Automation.Step<int>> { ["notify"] = new("notify", id => id > 0,
                    _ => { calls++; return Task.CompletedTask; }) }, () => Task.FromResult(true));
            await Assert.ThrowsAsync<ArgumentException>(() => plan.Publish(["unknown"], 0));
            await plan.Publish(["notify"], 0);
            Assert.Single(await plan.Simulate(["notify"], 1));
            Assert.Equal(1, calls);
            await plan.Run("ticket-1", 1);
            await plan.Run("ticket-1", 1);
            Assert.Equal(2, calls);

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

    [Fact]
    public async Task Public_metadata_and_sitemap_are_scoped()
    {
        var root = new Uri("https://example.test/");
        var seo = new DotBlaze.SEO.Metadata("Site", "Default");
        Assert.DoesNotContain("</script><script>", seo.Head(root, "</script><script>").Value);
        Assert.Contains("<title>Site</title>", seo.Head(root).Value);
        using var directory = new Scratch();
        async IAsyncEnumerable<Page> Pages()
        {
            await Task.Yield();
            yield return new(new(root, "one?a=b&c=d"), true, true);
            yield return new(new(root, "draft"), true, false);
            yield return new(new(root, "private"), false, true);
        }
        await Generator.Generate(directory.Path, root, Pages(), 1);
        var xml = XDocument.Load(Assert.Single(Directory.GetFiles(directory.Path, "pages-*.xml")));
        Assert.Equal("https://example.test/one?a=b&c=d", xml.Root!.Value);
        var index = Path.Combine(directory.Path, "sitemap.xml");
        var published = File.ReadAllBytes(index);
        async IAsyncEnumerable<Page> Interrupted()
        {
            await Task.Yield();
            yield return new(new(root, "replacement"), true, true);
            throw new IOException("Source unavailable");
        }
        await Assert.ThrowsAsync<IOException>(() => Generator.Generate(directory.Path, root, Interrupted(), 1));
        Assert.Equal(published, File.ReadAllBytes(index));
    }

    [Fact]
    public async Task Sitemap_treats_the_root_as_a_directory_with_or_without_a_trailing_slash()
    {
        using var directory = new Scratch();
        async IAsyncEnumerable<Page> Pages()
        {
            await Task.Yield();
            yield return new(new("https://example.test/blog/post?q=1"), true, true);
            yield return new(new("https://example.test/blogger/post"), true, true);
            yield return new(new("https://example.test/store/item"), true, true);
            yield return new(new("https://other.test/blog/post"), true, true);
        }
        foreach (var path in new[] { "blog", "blog/" })
        {
            await Generator.Generate(directory.Path, new("https://example.test/" + path), Pages());
            var index = XDocument.Load(Path.Combine(directory.Path, "sitemap.xml"));
            var url = new Uri(index.Root!.Value);
            Assert.StartsWith("https://example.test/blog/pages-", url.AbsoluteUri);
            var part = XDocument.Load(Path.Combine(directory.Path, url.Segments.Last()));
            Assert.Equal("https://example.test/blog/post?q=1", part.Root!.Value);
        }
    }

    [Fact]
    public void Backup_preserves_empty_directories_and_checks_their_integrity()
    {
        using var directory = new Scratch();
        var disk = Path.Combine(directory.Path, "disk");
        Directory.CreateDirectory(Path.Combine(disk, "nested", "empty"));
        using var dump = new MemoryStream("database"u8.ToArray());
        var snapshot = Snapshot.FromDump(dump, disk, Path.Combine(directory.Path, "archive"));
        var target = Path.Combine(directory.Path, "restored");
        Snapshot.Restore(snapshot, target);
        var empty = Path.Combine(target, "files", "nested", "empty");
        Assert.True(Directory.Exists(empty));
        Snapshot.Verify(target);
        Directory.Delete(empty);
        Assert.Throws<InvalidDataException>(() => Snapshot.Verify(target));
    }

    [Fact]
    public void Legacy_dump_without_a_files_directory_restores_an_empty_disk()
    {
        using var directory = new Scratch();
        var snapshot = Directory.CreateDirectory(Path.Combine(directory.Path, "old")).FullName;
        var dump = "database"u8.ToArray();
        File.WriteAllBytes(Path.Combine(snapshot, "database.dump"), dump);
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(dump));
        File.WriteAllText(Path.Combine(snapshot, "manifest.json"), $"{{\"database.dump\":\"{digest}\"}}");
        var target = Path.Combine(directory.Path, "target");
        Assert.Throws<ArgumentException>(() => Snapshot.Restore(snapshot, Path.Combine(snapshot, "nested")));
        Snapshot.Restore(snapshot, target);
        Snapshot.Verify(target);
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(target, "files")));
    }

    [Fact]
    public void Restore_checks_database_files_and_integrity()
    {
        using var directory = new Scratch();
        var disk = Directory.CreateDirectory(Path.Combine(directory.Path, "disk")).FullName;
        File.WriteAllText(Path.Combine(disk, "hello"), "world");
        using var source = new SqliteConnection("Data Source=:memory:");
        source.Open();
        using var sql = source.CreateCommand();
        sql.CommandText = "create table sample (n int); insert into sample values (5)";
        sql.ExecuteNonQuery();
        var snapshot = Snapshot.Create(source, disk, Path.Combine(directory.Path, "archive"));
        var target = Path.Combine(directory.Path, "restored");
        Snapshot.Restore(snapshot, target);
        using var copy = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = Path.Combine(target, "data.db"), Pooling = false }.ToString());
        copy.Open();
        using var query = copy.CreateCommand();
        query.CommandText = "select n from sample";
        Assert.Equal(5L, query.ExecuteScalar());
        Assert.Equal("world", File.ReadAllText(Path.Combine(target, "files", "hello")));
        Assert.Throws<IOException>(() => Snapshot.Restore(snapshot, target));
        File.AppendAllText(Path.Combine(snapshot, "files", "hello"), "bad");
        Assert.Throws<InvalidDataException>(() => Snapshot.Restore(snapshot, target + "-other"));
    }

    [Fact]
    public async Task Read_only_assistant_filters_before_inference()
    {
        var enabled = true;
        var reader = new DotBlaze.AI.Panel.Reader("one", () => Task.FromResult(enabled),
            _ => Task.FromResult<IEnumerable<DotBlaze.AI.Panel.Source>>([new("one", "Hello", "/one"), new("two", "Secret", "/two")]),
            prompt => { Assert.DoesNotContain("Secret", prompt); return Task.FromResult("Text"); });
        Assert.Equal("/one", Assert.Single((await reader.Ask("find")).Links));
        enabled = false;
        await Assert.ThrowsAsync<AuthorizationException>(() => reader.Ask("find"));
    }

    sealed class Scratch : IDisposable
    {
        readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("dbz-ops-");
        public string Path => directory.FullName;
        public void Dispose() => directory.Delete(true);
    }
}
