using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace DotBlaze.Tests;

[Collection("database")]
public class ReadReplicaTest
{
    // The "read server" is a second file with other rows, so a result shows where it came from.
    static async Task<TestApp> App(bool sticky = true)
    {
        var dir = Directory.CreateTempSubdirectory("dotblaze-replica-").FullName;
        var (write, read) = (Path.Combine(dir, "write.db"), Path.Combine(dir, "read.db"));
        foreach (var (file, name) in new[] { (read, "from read"), (write, "from write") })
            await (await TestApp.Create(Sqlite(file))).Run(() => Author.Create(new { Name = name, Password = "x" }));
        var settings = Sqlite(write);
        // TestApp.Create empties the database it is given, so the application under test starts on the other file.
        settings["database:connections:split:driver"] = "sqlite";
        settings["database:connections:split:database"] = "unused.db";
        settings["database:connections:split:write:database"] = write;
        settings["database:connections:split:read:database"] = read;
        settings["database:connections:split:sticky"] = sticky.ToString();
        settings["database:connections:sqlite:database"] = Path.Combine(dir, "other.db");
        var app = await TestApp.Create(settings);
        return app;
    }

    static Dictionary<string, string?> Sqlite(string file) => new()
    {
        ["database:default"] = "sqlite", ["database:connections:sqlite:driver"] = "sqlite", ["database:connections:sqlite:database"] = file,
    };

    static async Task<string> Name(DatabaseConnection db) => (string)(await db.Table("authors").OrderBy("id").First())!["name"]!;

    [Theory, InlineData(true), InlineData(false)]
    public async Task Reads_go_to_the_read_server_until_something_is_written(bool sticky)
    {
        var app = await App(sticky);
        await app.Run(async () =>
        {
            var db = DB.Connection("split");
            Assert.Equal("from read", await Name(db));
            Assert.Equal("from read", (await db.Select("SELECT name FROM authors"))[0]["name"]);
            Assert.Equal(1, await db.Table("authors").Count());
            Assert.Equal("from write", await Name(db.OnWriteConnection()));
            await db.Transaction(async () => Assert.Equal("from write", await Name(db)));
            Assert.Equal("from read", await Name(db));

            await db.Table("authors").Where("name", "nobody").Update(new { name = "x" });
            Assert.Equal(sticky ? "from write" : "from read", await Name(db));
        });
        await app.Run(async () => Assert.Equal("from read", await Name(DB.Connection("split"))));   // a new request
    }

    [Fact]
    public async Task Models_read_from_the_read_server_too()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var db = DB.Connection("split").Context;
            string First() => db.Database.SqlQueryRaw<string>("SELECT name AS Value FROM authors").AsEnumerable().First();
            Assert.Equal("from read", First());
            Assert.Equal("from read", (await db.Database.SqlQueryRaw<string>("SELECT name AS Value FROM authors").ToListAsync())[0]);
            await db.Database.ExecuteSqlRawAsync("UPDATE authors SET name = 'changed'");
            Assert.Equal("changed", First());
        });
    }

    // Wrong credentials for the read server: whatever fails went there. On every server database.
    [Fact]
    public async Task Routing_works_with_the_database_driver_under_test()
    {
        if (TestApp.Driver is "sqlite") return;
        var name = $"database:connections:{TestApp.Driver}:";
        var broken = await TestApp.Create(new() { [name + "read:password"] = "wrong" });
        await broken.Run(async () =>
        {
            await Assert.ThrowsAnyAsync<DbException>(() => DB.Table("authors").Get());
            await Assert.ThrowsAnyAsync<Exception>(() => Author.All());
            Assert.Empty(await Author.Query().OnWriteConnection().Get());
            var author = await Author.Create(new { Name = "A", Password = "x" });
            Assert.Single(await Author.All());
            Assert.Equal(author.Id, (await Author.Query().First())!.Id);
        });

        var app = await TestApp.Create(new() { [name + "read:host:0"] = "127.0.0.1", [name + "sticky"] = "false" });
        await app.Run(async () =>
        {
            var author = await Author.Create(new { Name = "A", Password = "x" });
            author.Books.Add(new Book { Title = "B", Price = 1 });
            await author.Save();
            for (var i = 0; i < 3; i++)
            {
                Assert.Single((await Author.Query().AsNoTracking().With(a => a.Books).Get())[0].Books);
                Assert.Equal(1, await Book.Query().Count());
                await foreach (var book in Book.Query().Cursor()) Assert.Equal("B", book.Title);
            }
            await DB.Transaction(async () => Assert.NotNull(await Book.Query().LockForUpdate().First()));
        });

        // A read server that does not answer (unless the database listens on every address) is skipped.
        var one = await TestApp.Create(new() { [name + "read:host:0"] = "127.0.0.3", [name + "read:host:1"] = "127.0.0.1" });
        for (var i = 0; i < 8; i++) await one.Run(async () => Assert.Empty(await Author.All()));
    }

    [Theory]
    [InlineData("SELECT * FROM a", true)]
    [InlineData("-- tag\n\nSELECT 1", true)]
    [InlineData("-- dotblaze:write\n\nSELECT 1", false)]
    [InlineData("SELECT * FROM a FOR UPDATE", false)]
    [InlineData("SELECT * INTO b FROM a", false)]
    [InlineData("WITH x AS (SELECT 1) SELECT * FROM x", true)]
    [InlineData("WITH x AS (DELETE FROM a RETURNING *) SELECT * FROM x", false)]
    [InlineData("INSERT INTO a VALUES (1) RETURNING id", false)]
    public void Only_statements_that_cannot_write_are_reads(string sql, bool read) => Assert.Equal(read, ReadReplicaRouting.IsRead(sql));
}
