using System.Data.Common;
using DotBlaze.Drivers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace DotBlaze.Tests;

[Collection("database")]
public class SchemaChangeTest
{
    static bool Oracle => TestApp.Driver == "oracle";

    static async Task With(Func<Task> test)
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            await Change(() =>
            {
                Schema.Create("shelves", t =>
                {
                    t.Id();
                    t.String("name");
                });
                Schema.Create("items", t =>
                {
                    t.Id();
                    t.ForeignId("shelf_id").Constrained("shelves").CascadeOnDelete();
                    t.String("title", 20).Default("none").Index();
                    t.Integer("votes").Nullable();
                    t.String("code", 10).Unique();
                });
                Schema.Create("item_notes", t =>
                {
                    t.Id();
                    t.ForeignId("item_id").Constrained("items").CascadeOnDelete();
                });
            });
            await DB.Table("shelves").Insert(new { name = "a" });
            await DB.Table("items").Insert(new { shelf_id = await Id("shelves"), title = "first", votes = 3, code = "x1" });
            await DB.Table("item_notes").Insert(new { item_id = await Id("items") });
            await test();
        });
    }

    static Task Change(Action migration) => Facade.Resolve<Migrator>().Execute(migration);
    static async Task<long> Id(string table) => Convert.ToInt64(await DB.Table(table).Value("id"));
    static Task Insert(object row) => DB.Table("items").Insert(row);

    [Fact]
    public Task Change_replaces_type_nullability_and_default_and_keeps_rows_and_children() => With(async () =>
    {
        var shelf = await Id("shelves");
        if (!Oracle)   // string columns are always nullable there
            await Assert.ThrowsAnyAsync<DbException>(() => Insert(new { shelf_id = shelf, title = (string?)null, votes = 1, code = "x2" }));

        await Change(() => Schema.Table("items", t =>
        {
            // SQL Server refuses to change a column while an index uses it.
            t.DropIndex("title");
            t.String("title", 500).Nullable().Change();
            t.BigInteger("votes").Default(7).Change();
        }));

        await Insert(new { shelf_id = shelf, title = new string('t', 400), code = "x2" });
        await Insert(new { shelf_id = shelf, code = "x3" });
        Assert.Equal(["first", new string('t', 400), null], (await DB.Table("items").OrderBy("id").Get()).Select(r => (string?)r["title"]));   // the default is gone
        Assert.Equal([3L, 7L, 7L], (await DB.Table("items").OrderBy("id").Get()).Select(r => Convert.ToInt64(r["votes"])));
        await Assert.ThrowsAnyAsync<DbException>(() => Insert(new { shelf_id = shelf, votes = (long?)null, code = "x4" }));
        await Assert.ThrowsAnyAsync<DbException>(() => Insert(new { shelf_id = shelf, code = "x1" }));   // the unique index is still there
        Assert.Equal(1, await DB.Table("item_notes").Count());

        // Foreign keys still work in both directions.
        await Assert.ThrowsAnyAsync<DbException>(() => Insert(new { shelf_id = 999, code = "x5" }));
        await DB.Table("shelves").Delete();
        Assert.Equal(0, await DB.Table("items").Count());
        Assert.Equal(0, await DB.Table("item_notes").Count());
    });

    [Fact]
    public Task A_string_can_become_text_and_a_number() => With(async () =>
    {
        await Change(() => Schema.Table("items", t =>
        {
            t.DropIndex("title");
            t.Text("title").Change();
        }));
        Assert.Equal("first", await DB.Table("items").Value("title"));
        await DB.Table("items").Update(new { title = new string('z', 9000), code = "42" });
        Assert.Equal(9000, ((string)(await DB.Table("items").Value("title"))!).Length);

        var toNumber = () => Change(() => Schema.Table("items", t =>
        {
            t.DropUnique("code");
            t.Integer("code").Change();
        }));
        if (Oracle) { await Assert.ThrowsAnyAsync<DbException>(toNumber); return; }   // only empty columns can change to another kind of type
        await toNumber();
        Assert.Equal(42, Convert.ToInt32(await DB.Table("items").Value("code")));
    });

    [Fact]
    public Task Shortening_a_column_never_cuts_off_values() => With(async () =>
    {
        if (TestApp.Driver == "sqlite") return;   // SQLite does not enforce lengths
        await Assert.ThrowsAnyAsync<DbException>(() => Change(() => Schema.Table("items", t =>
        {
            t.DropIndex("title");
            t.String("title", 3).Change();
        })));
        Assert.Equal("first", await DB.Table("items").Value("title"));
    });

    [Fact]
    public Task Rename_column_and_replace_a_column_in_one_step() => With(async () =>
    {
        await Change(() => Schema.Table("items", t =>
        {
            t.RenameColumn("votes", "old votes");
            t.Integer("votes").Default(1);
        }));
        var row = (await DB.Table("items").First())!;
        Assert.Equal(3, Convert.ToInt32(row["old votes"]));
        Assert.Equal(1, Convert.ToInt32(row["votes"]));
    });

    [Fact]
    public Task Drop_indexes_and_foreign_keys() => With(async () =>
    {
        await Change(() => Schema.Table("items", t =>
        {
            t.DropForeign("shelf_id");
            t.DropUnique("code");
            t.DropIndexNamed("items_title_index");
        }));
        await Insert(new { shelf_id = 999, code = "x1" });
        Assert.Equal(2, await DB.Table("items").Count());
        await Assert.ThrowsAnyAsync<Exception>(() => Change(() => Schema.Table("items", t => t.DropForeign("shelf_id"))));

        // Rows without a parent: the key cannot be added, and nothing changes.
        await Assert.ThrowsAnyAsync<Exception>(() => Change(() => Schema.Table("items", t => t.ForeignId("shelf_id").Constrained("shelves").Change())));
        Assert.Equal(2, await DB.Table("items").Count());

        await DB.Table("items").Where("shelf_id", 999).Delete();
        await Change(() => Schema.Table("items", t => t.ForeignId("shelf_id").Constrained("shelves").CascadeOnDelete().Change()));
        await Assert.ThrowsAnyAsync<DbException>(() => Insert(new { shelf_id = 999, code = "x2" }));

        await Change(() => Schema.Table("items", t => t.DropConstrainedForeignId("shelf_id")));
        await Insert(new { code = "x3" });
        Assert.False((await DB.Table("items").First())!.ContainsKey("shelf_id"));
    });

    [Fact]
    public Task HasTable_and_HasColumn_look_at_the_database() => With(async () =>
    {
        var found = new List<bool>();
        await Change(() => found.AddRange([
            Schema.HasTable("items"), Schema.HasTable("missing"),
            Schema.HasColumn("items", "title"), Schema.HasColumn("items", "title", "code"), Schema.HasColumn("items", "title", "missing"), Schema.HasColumn("missing", "id")]));
        Assert.Equal([true, false, true, true, false, false], found);
    });

    [Fact]
    public Task Changes_are_refused_in_Schema_Create() => With(async () =>
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => Change(() => Schema.Create("other", t => t.String("a").Change())));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Change(() => Schema.Create("other", t => t.DropIndex("a"))));
    });

    [Fact]
    public Task Sqlite_rebuild_keeps_the_rest_of_the_table() => With(async () =>
    {
        if (TestApp.Driver != "sqlite") return;
        await Change(() =>
        {
            Schema.Sql("""
                CREATE TABLE "odd, (name" ( -- a comment, with a comma (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    [kind] TEXT NOT NULL DEFAULT 'a,)''b' CHECK (kind <> 'x,('), /* , */
                    size TEXT COLLATE NOCASE,
                    twice TEXT GENERATED ALWAYS AS (size || size) VIRTUAL,
                    parent_id INTEGER REFERENCES "odd, (name" (id) ON DELETE CASCADE,
                    changed INTEGER DEFAULT 0 -- last column
                ) STRICT;
                """);
            Schema.Sql("CREATE TRIGGER odd_trigger AFTER UPDATE OF size ON \"odd, (name\" BEGIN UPDATE \"odd, (name\" SET changed = changed + 1 WHERE id = new.id; END");
            Schema.Sql("CREATE VIEW odd_view AS SELECT id, size FROM \"odd, (name\"");
            Schema.Sql("CREATE INDEX odd_partial ON \"odd, (name\" (size) WHERE changed = 0");
        });
        const string table = "\"odd, (name\"";
        await DB.Statement($"INSERT INTO {table} (id, size) VALUES (1, 'S'), (9, 'gone')");
        await DB.Statement($"INSERT INTO {table} (id, size, parent_id) VALUES (2, 'child', 1)");
        await DB.Statement($"DELETE FROM {table} WHERE id = 9");

        // One rebuild with a column change and a new foreign key.
        await Change(() => Schema.Table("odd, (name", t => t.BigInteger("changed").Nullable().Default(5).Change()));

        var rows = await DB.Select($"SELECT id, size, twice, kind, changed FROM {table} ORDER BY id");
        Assert.Equal(2, rows.Count);
        Assert.Equal("SS", rows[0]["twice"]);
        Assert.Equal("a,)'b", rows[0]["kind"]);
        await Assert.ThrowsAnyAsync<DbException>(() => DB.Statement($"INSERT INTO {table} (kind) VALUES ('x,(')"));   // CHECK
        await DB.Statement($"INSERT INTO {table} (size) VALUES ('new')");
        var added = (await DB.Select($"SELECT id, changed FROM {table} WHERE size = 'NEW'")).Single();   // NOCASE
        Assert.True(Convert.ToInt64(added["id"]) >= 10);   // the ID of the deleted row 9 is not used again
        Assert.Equal(5L, added["changed"]);
        await DB.Statement($"UPDATE {table} SET size = 'T' WHERE id = 1");
        Assert.Equal(1L, (await DB.Select($"SELECT changed FROM {table} WHERE id = 1")).Single()["changed"]);   // trigger
        Assert.Equal(3, (await DB.Select("SELECT * FROM odd_view")).Count);
        Assert.Single(await DB.Select("SELECT name FROM sqlite_master WHERE name = 'odd_partial'"));
        await DB.Statement($"DELETE FROM {table} WHERE id = 1");
        Assert.Empty(await DB.Select($"SELECT id FROM {table} WHERE id = 2"));   // the self-reference still cascades

        // Constraints inside the column's own definition would be lost, so the change is refused.
        await Assert.ThrowsAsync<NotSupportedException>(() => Change(() => Schema.Table("odd, (name", t => t.String("kind").Change())));
        // Foreign keys are enforced again afterwards.
        Assert.Equal(1L, (await DB.Select("PRAGMA foreign_keys")).Single().Values.Single());
    });

    [Fact]
    public Task Sqlite_rebuild_is_refused_inside_a_transaction() => With(async () =>
    {
        if (TestApp.Driver != "sqlite") return;
        await DB.Transaction(async () => await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Change(() => Schema.Table("items", t => t.Integer("votes").Change()))));
        Assert.Equal(1, await DB.Table("item_notes").Count());
    });
}
