namespace DotBlaze.Tests;

[Collection("database")]
public class RowLockTest
{
    static readonly string Dialect = TestApp.Driver;

    static async Task<(TestApp App, long First, long Second)> Books()
    {
        var app = await TestApp.Create();
        var ids = await app.Run(async () =>
        {
            var author = await Author.Create(new { Name = "Ali", Password = "secret" });
            var first = new Book { AuthorId = author.Id, Title = "First", Price = 0 };
            var second = new Book { AuthorId = author.Id, Title = "Second", Price = 0 };
            await first.Save();
            await second.Save();
            return (first.Id, second.Id);
        });
        return (app, ids.Item1, ids.Item2);
    }

    // Reads, waits, and writes back: without a lock the parallel transactions overwrite each other's result.
    static async Task CountsExactly(Func<long, Task> addOne)
    {
        var (app, id, _) = await Books();
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => app.Run(() => DB.Transaction(() => addOne(id))))));
        Assert.Equal(6m, (await app.Run(() => Book.FindOrFail(id))).Price);
    }

    [Fact]
    public Task Model_find() => CountsExactly(async id =>
    {
        var book = await Book.Query().LockForUpdate().FindOrFail(id);
        await Task.Delay(20);
        book.Price += 1;
        await book.Save();
    });

    [Fact]
    public Task Model_query_without_a_limit() => CountsExactly(async id =>
    {
        var book = (await Book.Where(b => b.Id == id).OrderBy(b => b.Title).LockForUpdate().Get()).Single();
        await Task.Delay(20);
        book.Price += 1;
        await book.Save();
    });

    [Fact]
    public async Task Model_find_with_relations()
    {
        if (Dialect == "oracle")
        {
            var (app, first, _) = await Books();
            await app.Run(() => DB.Transaction(() => Assert.ThrowsAsync<NotSupportedException>(() => Book.With(b => b.Tags).LockForUpdate().Find(first))));
            return;
        }
        await CountsExactly(async id =>
        {
            // A collection puts the limited book query in a subquery; the author adds a join.
            var book = await Book.With(b => b.Tags).With(b => b.Author).LockForUpdate().FindOrFail(id);
            Assert.Equal("Ali", book.Author!.Name);
            await Task.Delay(20);
            book.Price += 1;
            await book.Save();
        });
    }

    [Fact]
    public Task Model_that_was_already_loaded_is_read_again() => CountsExactly(async id =>
    {
        // SQLite's transaction already holds the lock here; elsewhere this value is usually out of date.
        await Book.FindOrFail(id);
        await Task.Delay(20);
        var book = await Book.Query().LockForUpdate().FindOrFail(id);
        book.Price += 1;
        await book.Save();
    });

    [Fact]
    public Task Table_query() => CountsExactly(async id =>
    {
        var row = await DB.Table("books").Where("id", id).OrderBy("title").LockForUpdate().First();
        await Task.Delay(20);
        await DB.Table("books").Where("id", id).Update(new { price = Convert.ToDecimal(row!["price"]) + 1 });
    });

    [Fact]
    public async Task Table_query_with_an_outer_join()
    {
        await CountsExactly(async id =>
        {
            var price = (await DB.Table("books as b").LeftJoin("book_tag as bt", "bt.book_id", "=", "b.id")
                .Where("b.id", id).Select("b.price").LockForUpdate().Get()).Single()["price"];
            await Task.Delay(20);
            await DB.Table("books").Where("id", id).Update(new { price = Convert.ToDecimal(price) + 1 });
        });
    }

    [Fact]
    public async Task Aggregates_counts_and_pagination_work_on_a_locked_query()
    {
        var (app, _, _) = await Books();
        await app.Run(() => DB.Transaction(async () =>
        {
            var query = Book.Where(b => b.Price == 0).OrderBy(b => b.Id).LockForUpdate();
            Assert.Equal(2, await query.Count());
            Assert.True(await query.Exists());
            Assert.Equal(2, (await query.Paginate(1, page: 1)).Total);
            var counted = await Book.Query().WithCount(b => b.Tags).OrderBy(b => b.Id).LockForUpdate().Get();
            Assert.Equal(["First", "Second"], counted.Select(b => b.Title));
            Assert.Equal(0, counted[0].GetAttribute<int>("TagsCount"));

            var table = DB.Table("books").LockForUpdate();
            Assert.Equal(2, await table.Count());
            Assert.True(await table.Exists());
            Assert.Equal(["First"], await DB.Table("books").OrderBy("id").Limit(1).LockForUpdate().Pluck("title"));
        }));
    }

    [Fact]
    public async Task Needs_a_transaction()
    {
        var (app, id, _) = await Books();
        await app.Run(async () =>
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Book.Query().LockForUpdate().Find(id));
            await Assert.ThrowsAsync<InvalidOperationException>(() => DB.Table("books").LockForUpdate().First());
            await Assert.ThrowsAsync<InvalidOperationException>(() => DB.Table("books").SharedLock().Get<Book>());
        });
    }

    [Fact]
    public async Task Unsaved_changes_stay_on_the_earlier_instance()
    {
        var (app, id, _) = await Books();
        await app.Run(() => DB.Transaction(async () =>
        {
            var earlier = await Book.FindOrFail(id);
            earlier.Title = "Edited";
            var locked = await Book.Query().LockForUpdate().FindOrFail(id);
            Assert.NotSame(earlier, locked);
            Assert.Equal("First", locked.Title);
            locked.Price = 5;
            await locked.Save();
            await earlier.Save();
        }));
        var saved = await app.Run(() => Book.FindOrFail(id));
        Assert.Equal(("Edited", 5m), (saved.Title, saved.Price));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Locks_the_selected_rows_only_and_shared_locks_can_coexist(bool models)
    {
        if (Dialect is "sqlite") return;   // one writer per database
        var (app, first, second) = await Books();
        Task Lock(long id, bool shared) => models
            ? (shared ? Book.Query().SharedLock() : Book.Query().LockForUpdate()).Find(id)
            : (shared ? DB.Table("books").SharedLock() : DB.Table("books").LockForUpdate()).Find(id);

        async Task<bool> Blocked(bool held, Func<Task> wanted)
        {
            var locked = new TaskCompletionSource();
            var release = new TaskCompletionSource();
            var holder = Task.Run(() => app.Run(() => DB.Transaction(async () =>
            {
                await Lock(first, held);
                locked.SetResult();
                await release.Task;
            })));
            await Task.WhenAny(locked.Task, holder);
            var other = Task.Run(() => app.Run(() => DB.Transaction(wanted)));
            // A free row answers well within the first period; a blocked one must still be waiting after it.
            var blocked = await Task.WhenAny(other, Task.Delay(1500)) != other;
            release.SetResult();
            await Task.WhenAll(holder, other).WaitAsync(TimeSpan.FromSeconds(20));
            return blocked;
        }

        Assert.True(await Blocked(held: false, () => Lock(first, shared: false)));
        Assert.False(await Blocked(held: false, () => Lock(second, shared: false)));
        if (Dialect == "oracle")
        {
            await Assert.ThrowsAsync<NotSupportedException>(() => app.Run(() => DB.Transaction(() => Lock(first, shared: true))));
            return;
        }
        Assert.False(await Blocked(held: true, () => Lock(first, shared: true)));
        // SQL Server grants an update lock next to a shared one, but the write itself waits everywhere.
        Assert.True(await Blocked(held: true, () => DB.Table("books").Where("id", first).Update(new { price = 1m })));
    }

    [Theory]
    [InlineData("pgsql", "SELECT b.id FROM books AS b LEFT JOIN authors AS a ON b.author_id = a.id",
        "SELECT b.id FROM books AS b LEFT JOIN authors AS a ON b.author_id = a.id FOR UPDATE OF b")]
    [InlineData("pgsql", "SELECT b0.id FROM (\n SELECT b.id FROM books AS b\n LIMIT @p\n) AS b0\nLEFT JOIN tags AS t ON TRUE",
        "SELECT b0.id FROM (\n SELECT b.id FROM books AS b\n LIMIT @p FOR UPDATE OF b\n) AS b0\nLEFT JOIN tags AS t ON TRUE")]
    [InlineData("mysql", "SELECT 'it\\'s FROM x (', (SELECT COUNT(*) FROM `books` AS `b0`) FROM `books` AS `b`",
        "SELECT 'it\\'s FROM x (', (SELECT COUNT(*) FROM `books` AS `b0`) FROM `books` AS `b` FOR UPDATE")]
    [InlineData("sqlsrv", "SELECT (SELECT COUNT(*) FROM [books] AS [b0]), [b].[from] FROM [books] AS [b] WHERE [b].[id] = @p",
        "SELECT (SELECT COUNT(*) FROM [books] AS [b0]), [b].[from] FROM [books] AS [b] WITH (ROWLOCK, UPDLOCK) WHERE [b].[id] = @p")]
    [InlineData("oracle", "SELECT \"b\".\"id\" FROM \"books\" \"b\" WHERE \"b\".\"id\" = :p",
        "SELECT \"b\".\"id\" FROM \"books\" \"b\" WHERE \"b\".\"id\" = :p FOR UPDATE")]
    [InlineData("oracle", "SELECT \"b\".\"id\" FROM \"books\" \"b\" WHERE \"b\".\"id\" > :p ORDER BY \"b\".\"id\" FETCH FIRST :n ROWS ONLY",
        "SELECT \"b\".\"id\" FROM \"books\" \"b\" WHERE \"b\".ROWID IN (SELECT \"b\".ROWID FROM \"books\" \"b\" WHERE \"b\".\"id\" > :p ORDER BY \"b\".\"id\" FETCH FIRST :n ROWS ONLY) ORDER BY \"b\".\"id\" FOR UPDATE")]
    [InlineData("sqlite", "SELECT 1", "SELECT 1")]
    public void Lock_goes_on_the_select_that_reads_the_models_table(string dialect, string sql, string expected)
    {
        var tag = $"-- first tag\n-- {RowLocks.Tag(RowLock.Update, "books")}\n\n";
        Assert.Equal(tag + expected, RowLocks.Apply(tag + sql, dialect));
        Assert.Equal(sql, RowLocks.Apply(sql, dialect));
    }

    [Fact]
    public void Refuses_to_guess_when_the_query_starts_with_another_table()
    {
        var tag = $"-- {RowLocks.Tag(RowLock.Update, "books")}\n\n";
        Assert.Throws<NotSupportedException>(() => RowLocks.Apply(tag + "SELECT 1 FROM authors AS a", "pgsql"));
        Assert.Throws<NotSupportedException>(() => RowLocks.Apply(tag + "SELECT 1", "pgsql"));
    }
}
