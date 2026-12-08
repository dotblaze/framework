namespace DotBlaze.Tests;

/// <summary>Records what the observer of <see cref="Locked"/> (registered with [ObservedBy]) saw.</summary>
public sealed class LockedObserver
{
    public static readonly List<string> Seen = [];
    public void Creating(Locked model) => Seen.Add("creating:" + model.Name);
    public Task Created(Locked model) { Seen.Add("created:" + model.Name); return Task.CompletedTask; }
    public void Deleted(Locked model) => Seen.Add("deleted:" + model.Name);
}

public sealed class TagObserver
{
    public static readonly List<string> Seen = [];
    public void Saved(Tag tag) => Seen.Add("saved:" + tag.Name);
}

public sealed record BookSold(long BookId) : IShouldDispatchAfterCommit;

/// <summary>Discovered automatically: one class, several listeners.</summary>
public sealed class AuditSubscriber : IEventSubscriber
{
    public static readonly List<string> Seen = [];
    public void Subscribe(EventSubscriptions events)
    {
        events.Listen<BookSold>(e => Seen.Add("sold:" + e.BookId));
        events.Listen("eloquent.created: DotBlaze.Tests.Tag", (name, e) => { Seen.Add(name); return Task.CompletedTask; });
    }
}

[Collection("database")]
public class QueryBuilderTest
{
    static async Task<long> NewAuthor(string name, bool active = true) =>
        await DB.Table("authors").InsertGetId(new { name, password = "x", settings = "{}", is_active = active, created_at = DateTime.UtcNow });

    [Fact]
    public async Task Table_queries_filter_join_group_and_aggregate()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var ali = await NewAuthor("Ali");
            var budi = await NewAuthor("Budi", active: false);
            Assert.NotEqual(ali, budi);
            Assert.Equal("Ali", (await DB.Table("authors").Find(ali))!["name"]);

            await DB.Table("books").Insert(new object[]
            {
                new { author_id = ali, title = "A1", price = 10m, status = "Published" },
                new { author_id = ali, title = "A2", price = 20m, status = "Draft" },
                new { author_id = budi, title = "B1", price = 30m, status = "Published" },
                new { author_id = budi, title = "B2", price = 40m, status = "Published", deleted_at = DateTime.UtcNow },
            });

            var books = DB.Table("books");
            // Raw SQL quotes its identifiers: Oracle folds unquoted names to upper case.
            var price = DB.Connection().Quote("price");
            Assert.Equal(4, await books.Count());
            Assert.Equal(["A1", "B1"], (await DB.Table("books").Where("status", "Published").WhereNull("deleted_at").OrderBy("title").Pluck("title")).Cast<string>());
            Assert.Equal(["A2", "B1"], (await DB.Table("books").Where(q => q.Where("title", "A2").OrWhere("title", "B1")).OrderBy("title").Pluck("title")).Cast<string>());
            Assert.Equal(2, await DB.Table("books").WhereIn("title", new[] { "A1", "B2", "zzz" }).Count());
            Assert.Equal(0, await DB.Table("books").WhereIn("title", Array.Empty<string>()).Count());
            Assert.Equal(3, await DB.Table("books").WhereNotIn("title", new[] { "A1" }).Count());
            Assert.Equal(2, await DB.Table("books").WhereBetween("price", 15m, 35m).Count());
            Assert.Equal(1, await DB.Table("books").WhereNotNull("deleted_at").Count());
            Assert.Equal(1, await DB.Table("books").WhereRaw($"{price} > ? * 2", 10m).Where("status", "!=", "Draft").WhereNull("deleted_at").Count());
            Assert.Equal("B2", await DB.Table("books").OrderByDesc("price").Value("title"));
            Assert.Equal(["B1", "B2"], (await DB.Table("books").OrderBy("price").Skip(2).Take(5).Pluck("title")).Cast<string>());
            Assert.Equal(["A2"], (await DB.Table("books").OrderBy("price").ForPage(2, 1).Pluck("title")).Cast<string>());

            Assert.Equal(100m, await DB.Table("books").Sum("price"));
            Assert.Equal(25m, await DB.Table("books").Avg("price"));
            Assert.Equal(40m, Convert.ToDecimal(await DB.Table("books").Max("price")));
            Assert.True(await DB.Table("books").Where("title", "A1").Exists());
            Assert.True(await DB.Table("books").Where("title", "nope").DoesntExist());

            var joined = await DB.Table("books").Join("authors", "authors.id", "=", "books.author_id")
                .Select("books.title", "authors.name as author").Where("authors.is_active", true).OrderBy("books.title").Get();
            Assert.Equal(["A1:Ali", "A2:Ali"], joined.Select(r => $"{r["title"]}:{r["author"]}"));

            var totals = await DB.Table("books").Select("author_id", DB.Raw($"SUM({price}) AS {DB.Connection().Quote("total")}")).GroupBy("author_id")
                .Having(DB.Raw($"SUM({price})"), ">", 50m).Get();
            Assert.Equal(budi, Convert.ToInt64(Assert.Single(totals)["author_id"]));
            Assert.Equal(2, await DB.Table("books").Select("author_id").Distinct().Count());

            var byId = await DB.Table("books").Pluck("title", "id");
            Assert.Equal(4, byId.Count);

            var typed = await DB.Table("books").OrderBy("price").Get<BookRow>();
            Assert.Equal("A1", typed[0].Title);
            Assert.Equal(10m, typed[0].Price);
        });
    }

    public sealed class BookRow
    {
        public string Title { get; set; } = "";
        public decimal Price { get; set; }
    }

    [Fact]
    public async Task Table_writes_update_increment_upsert_and_delete()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var ali = await NewAuthor("Ali");
            await DB.Table("books").Insert(new { author_id = ali, title = "T", price = 10m });

            Assert.Equal(1, await DB.Table("books").Where("title", "T").Update(new { price = 12m }));
            Assert.Equal(1, await DB.Table("books").Where("title", "T").Increment("price", 3, new { status = "Published" }));
            var row = (await DB.Table("books").Where("title", "T").First())!;
            Assert.Equal(15m, Convert.ToDecimal(row["price"]));
            Assert.Equal("Published", row["status"]);
            await DB.Table("books").Where("title", "T").Decrement("price");
            Assert.Equal(14m, Convert.ToDecimal(await DB.Table("books").Where("title", "T").Value("price")));

            await DB.Table("tags").Upsert(new object[] { new { name = "c#", secret = "1" }, new { name = "go", secret = "2" } }, ["name"]);
            await DB.Table("tags").Upsert(new object[] { new { name = "c#", secret = "3" }, new { name = "rust", secret = "4" } }, ["name"], ["secret"]);
            var tags = await DB.Table("tags").OrderBy("name").Get();
            Assert.Equal(["c#:3", "go:2", "rust:4"], tags.Select(t => $"{t["name"]}:{t["secret"]}"));

            Assert.Equal(1, await DB.Table("tags").Where("name", "go").Delete());
            await DB.Table("lockeds").Insert(new object[] { new { name = "a" }, new { name = "b" } });
            await DB.Table("lockeds").Truncate();
            Assert.Equal(0, await DB.Table("lockeds").Count());
        });
    }

    [Fact]
    public async Task Chunks_and_table_pagination()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var author = await NewAuthor("Ali");
            await DB.Table("books").Insert(Enumerable.Range(1, 7).Select(i => new { author_id = author, title = $"B{i}", price = (decimal)i }).ToList());

            var sizes = new List<int>();
            await DB.Table("books").OrderBy("id").Chunk(3, rows => { sizes.Add(rows.Count); return Task.FromResult(true); });
            Assert.Equal([3, 3, 1], sizes);
            await Assert.ThrowsAsync<InvalidOperationException>(() => DB.Table("books").Chunk(3, _ => Task.FromResult(true)));

            // ChunkById keeps working while the callback deletes the rows it got.
            var seen = 0;
            await DB.Table("books").ChunkById(2, async rows =>
            {
                seen += rows.Count;
                await DB.Table("books").WhereIn("id", rows.Select(r => r["id"])).Update(new { status = "Published" });
                return true;
            });
            Assert.Equal(7, seen);
            Assert.Equal(7, await DB.Table("books").Where("status", "Published").Count());

            var page = await DB.Table("books").OrderBy("id").Paginate(3, page: 3);
            Assert.Equal((7, 3, 1), (page.Total, page.LastPage, page.Items.Count));
            var simple = await DB.Table("books").OrderBy("id").SimplePaginate(3, page: 2);
            Assert.Equal(3, simple.Items.Count);
            Assert.True(simple.HasMorePages);
        });
    }

    [Fact]
    public async Task Model_queries_update_increment_delete_and_restore_in_bulk()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var author = await Author.Create(new { Name = "Ali", Password = "secret" });
            foreach (var title in new[] { "One", "Two", "Three" })
                await new Book { AuthorId = author.Id, Title = title, Price = 5 }.Save();

            Assert.Equal(2, await Book.Where(b => b.Title != "One").Update(new { Price = 7m, Status = BookStatus.Published }));
            Assert.Equal(3, await Book.Query().Increment(b => b.Price, 1m));
            await Book.Where(b => b.Title == "One").Decrement(b => b.Price);
            var prices = (await Book.OrderBy(b => b.Title).Get()).Select(b => (b.Title, b.Price, b.Status));
            Assert.Equal([("One", 5m, BookStatus.Draft), ("Three", 8m, BookStatus.Published), ("Two", 8m, BookStatus.Published)], prices);

            var before = (await Author.FindOrFail(author.Id)).UpdatedAt;
            await Task.Delay(20);
            await Author.Where(a => a.Id == author.Id).Update(new { IsActive = false });
            var updated = await Author.FindOrFail(author.Id);
            Assert.False(updated.IsActive);
            Assert.True(updated.UpdatedAt > before);   // timestamps are set like Laravel's query update

            Assert.Equal(2, await Book.Where(b => b.Price == 8).Delete());   // soft delete
            Assert.Equal(1, await Book.Query().Count());
            Assert.Equal(2, await Book.OnlyTrashed().Count());
            Assert.Equal(1, await Book.OnlyTrashed().Where(b => b.Title == "Two").Restore());
            Assert.Equal(2, await Book.Query().Count());
            Assert.Equal(3, await Book.WithTrashed().ForceDelete());
            Assert.Equal(0, await DB.Table("books").Count());

            await Assert.ThrowsAsync<ArgumentException>(() => Book.Query().Update(new { Nope = 1 }));
        });
    }

    [Fact]
    public async Task Model_simple_and_cursor_pagination()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var author = await Author.Create(new { Name = "Ali", Password = "secret" });
            for (var i = 1; i <= 5; i++) await new Book { AuthorId = author.Id, Title = $"B{i}", Price = i }.Save();

            var simple = await Book.OrderBy(b => b.Id).SimplePaginate(2, page: 3);
            Assert.Equal(["B5"], simple.Items.Select(b => b.Title));
            Assert.False(simple.HasMorePages);
            Assert.Equal("?page=2", simple.PreviousPageUrl);

            var first = await Book.Query().CursorPaginate(b => b.Id, 2);
            Assert.Equal(["B1", "B2"], first.Items.Select(b => b.Title));
            Assert.Null(first.PreviousCursor);
            var second = await Book.Query().CursorPaginate(b => b.Id, 2, first.NextCursor);
            Assert.Equal(["B3", "B4"], second.Items.Select(b => b.Title));
            var third = await Book.Query().CursorPaginate(b => b.Id, 2, second.NextCursor);
            Assert.Equal(["B5"], third.Items.Select(b => b.Title));
            Assert.Null(third.NextCursor);
            var back = await Book.Query().CursorPaginate(b => b.Id, 2, third.PreviousCursor);
            Assert.Equal(["B3", "B4"], back.Items.Select(b => b.Title));
            Assert.NotNull(back.NextCursor);
            Assert.NotNull(back.PreviousCursor);

            var byTitleDesc = await Book.Query().CursorPaginate(b => b.Title, 3, descending: true);
            Assert.Equal(["B5", "B4", "B3"], byTitleDesc.Items.Select(b => b.Title));
            var next = await Book.Query().CursorPaginate(b => b.Title, 3, byTitleDesc.NextCursor, descending: true);
            Assert.Equal(["B2", "B1"], next.Items.Select(b => b.Title));

            Assert.Equal(["B1", "B2"], (await Book.Query().CursorPaginate(b => b.Id, 2, "not-a-cursor")).Items.Select(b => b.Title));

            var links = (await Book.OrderBy(b => b.Id).Paginate(1, page: 3)).Links().ToString()!;
            Assert.Contains("aria-current=\"page\" class=\"px-3 py-1 rounded border border-gray-800 bg-gray-800 text-white\">3</span>", links);
            Assert.Contains("href=\"?page=2\" rel=\"prev\"", links);
            Assert.Contains("href=\"?page=4\" rel=\"next\"", links);
        });
    }

    [Fact]
    public async Task Observers_wildcards_subscribers_and_after_commit_events()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            LockedObserver.Seen.Clear();
            var locked = new Locked { Name = "x" };
            await locked.Save();
            await locked.Delete();
            Assert.Equal(["creating:x", "created:x", "deleted:x"], LockedObserver.Seen);

            TagObserver.Seen.Clear();
            Tag.Observe<TagObserver>();
            var names = new List<string>();
            Event.Listen("eloquent.*: DotBlaze.Tests.Tag", (name, _) => names.Add(name));
            AuditSubscriber.Seen.Clear();
            await new Tag { Name = "php", Secret = "s" }.Save();
            Assert.Equal(["saved:php"], TagObserver.Seen);
            Assert.Equal(["eloquent.saving: DotBlaze.Tests.Tag", "eloquent.creating: DotBlaze.Tests.Tag", "eloquent.created: DotBlaze.Tests.Tag", "eloquent.saved: DotBlaze.Tests.Tag"], names);
            Assert.Equal(["eloquent.created: DotBlaze.Tests.Tag"], AuditSubscriber.Seen);

            // After-commit events wait for the transaction, and are dropped when it rolls back.
            AuditSubscriber.Seen.Clear();
            await DB.Transaction(async () =>
            {
                await Event.Dispatch(new BookSold(1));
                Assert.Empty(AuditSubscriber.Seen);
            });
            Assert.Equal(["sold:1"], AuditSubscriber.Seen);

            await Assert.ThrowsAsync<InvalidOperationException>(() => DB.Transaction(async () =>
            {
                await Event.Dispatch(new BookSold(2));
                throw new InvalidOperationException("rollback");
            }));
            await Event.Dispatch(new BookSold(3));   // no transaction: right away
            Assert.Equal(["sold:1", "sold:3"], AuditSubscriber.Seen);
        });
    }
}
