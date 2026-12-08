using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Nodes;

namespace DotBlaze.Tests;

public class ManualRecord : Model<ManualRecord>
{
    [DatabaseGenerated(DatabaseGeneratedOption.None)] public string Id { get; set; } = "";
    [Fillable] public string Name { get; set; } = "";
    public string Code { get => field.ToUpperInvariant(); set; } = "";
}

public class ModelNote : Model<ModelNote>
{
    public long Id { get; set; }
    public long? BookId { get; set; }
    public Book? Book { get; set; }
    [Fillable] public string Body { get; set; } = "";
    public string SubjectType { get; set; } = "";
    public long SubjectId { get; set; }
}

[Collection("database")]
public class ModelFeaturesTest
{
    [Fact]
    public async Task Explicit_EF_saves_keep_model_identity_without_a_facade_scope()
    {
        var app = await TestApp.Create();
        var model = new ManualRecord { Id = "ef-key", Name = "EF" };
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatabaseManager>().Context();
            db.Add(model);
            await db.SaveChangesAsync();
            Assert.True(model.Exists);
        }
        await app.Run(async () =>
        {
            model.Name = "Active record";
            await model.Save();
            Assert.Equal(1, await ManualRecord.Query().Count());
            Assert.Equal("Active record", (await ManualRecord.FindOrFail("ef-key")).Name);
        });
    }

    [Fact]
    public async Task Factories_preserve_pending_edits_on_a_parent_from_another_scope()
    {
        var app = await TestApp.Create();
        var parent = await app.Run(() => Author.Create(new { Name = "saved parent", Password = "x" }));
        parent.Name = "pending parent";
        await app.Run(async () =>
        {
            await Book.Factory().For(parent).Create();
            Assert.Equal("saved parent", await DB.Table("authors").Where("id", parent.Id).Value("name"));
            Assert.True(parent.IsDirty("Name"));
            await parent.Save();
            Assert.Equal("pending parent", await DB.Table("authors").Where("id", parent.Id).Value("name"));
        });
    }

    [Fact]
    public async Task Save_isolates_other_changes_preserves_them_on_failure_and_supports_manual_keys()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var first = await Author.Create(new { Name = "first", Password = "x" });
            var other = await Author.Create(new { Name = "other", Password = "x" });
            other.Name = "pending";
            other.Password = "pending-secret";
            var pending = new Tag { Name = "pending tag" };
            DB.Connection().Context.Add(pending);
            first.Name = "saved";
            await first.Save();
            Assert.Equal("other", await DB.Table("authors").Where("id", other.Id).Value("name"));
            Assert.True(Hash.IsHashed((string)(await DB.Table("authors").Where("id", other.Id).Value("password"))!));
            Assert.Equal(0, await DB.Table("tags").Count());
            Assert.True(other.IsDirty());
            Assert.Equal(EntityState.Added, DB.Connection().Context.Entry(pending).State);
            await other.Save();
            Assert.True(Hash.Check("pending-secret", (string)(await DB.Table("authors").Where("id", other.Id).Value("password"))!));
            await pending.Save();
            Assert.True(pending.Id > 0);

            other.Name = "still pending";
            var duplicate = new Tag { Name = "pending tag" };
            await Assert.ThrowsAsync<DbUpdateException>(() => duplicate.Save());
            Assert.True(other.IsDirty());
            Assert.Equal("pending", await DB.Table("authors").Where("id", other.Id).Value("name"));
            DB.Connection().Context.Entry(duplicate).State = EntityState.Detached;

            var manual = new ManualRecord { Id = "manual-key", Name = "inserted" };
            await manual.Save();
            Assert.True(manual.Exists);
            Assert.Equal("inserted", (await ManualRecord.FindOrFail("manual-key")).Name);
            var fresh = (await manual.Fresh())!;
            fresh.Name = "fresh update";
            await fresh.Save();
            Assert.Equal("fresh update", await DB.Table("manual_records").Where("id", "manual-key").Value("name"));
            Assert.Equal("inserted", manual.Name); // the other instance remains its own snapshot
            manual.Code = "lower";
            await manual.Save();
            manual.Code = "LoWeR";
            Assert.True(manual.IsDirty("Code")); // EF persists the backing field, even when the getter returns the same text
            await manual.Save();
            Assert.Equal("LoWeR", await DB.Table("manual_records").Where("id", manual.Id).Value("code"));
            Assert.Equal("LoWeR", DB.Connection().Context.Entry(manual.Replicate()).Property("Code").CurrentValue);
        });
    }

    [Fact]
    public async Task New_related_models_get_casts_and_events_but_existing_related_edits_are_not_flushed()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var events = Event.Fake();
            var book = new Book { Title = "graph", Author = new Author { Name = "new parent", Password = "secret" } };
            book.Tags.Add(new Tag { Name = "new tag" });
            await book.Save();
            Assert.True(Hash.IsHashed(book.Author.Password));
            Assert.NotNull(book.Author.CreatedAt);
            events.AssertDispatched<Created<Author>>();
            events.AssertDispatched<Created<Tag>>();
            book.Author.Name = "pending parent";
            book.Tags[0].Name = "pending tag";
            book.Title = "changed book";
            await book.Save();
            Assert.Equal("new parent", await DB.Table("authors").Where("id", book.AuthorId).Value("name"));
            Assert.Equal("new tag", await DB.Table("tags").Where("id", book.Tags[0].Id).Value("name"));
        });
    }

    [Fact]
    public async Task Helpers_handle_matching_rows_uniqueness_races_and_replication()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var made = await Tag.FirstOrNew(new { Name = "new" });
            Assert.False(made.Exists);
            Assert.Equal(0, await Tag.Query().Count());
            var created = await Tag.FirstOrCreate(new { Name = "new" });
            Assert.Equal(created.Id, (await Tag.FirstOrCreate(new { Name = "new" })).Id);
            await Author.FirstOrCreate(new { Name = "author" }, new { Password = "x" });
            var updated = await Author.UpdateOrCreate(new { Name = "author" }, new { Password = "updated" });
            Assert.True(Hash.Check("updated", updated.Password));
            var copy = updated.Replicate();
            Assert.False(copy.Exists);
            Assert.Equal(0, copy.Id);
            Assert.Null(copy.CreatedAt);
            copy.Name = "copy";
            await copy.Save();
            Assert.Equal(2, await Author.Query().Count());

            Event.Listen<Creating<Tag>>(async e =>
            {
                if (e.Model.Name == "race") await DB.Table("tags").Insert(new { name = "race", secret = "" });
            });
            Assert.True((await Tag.FirstOrCreate(new { Name = "race" })).Exists);
            Assert.Equal(1, await Tag.Where(t => t.Name == "race").Count());
            await Assert.ThrowsAsync<DbUpdateException>(() => Tag.FirstOrCreate(new { Name = "missing" }, new { Name = "new" }));
        });
    }

    [Fact]
    public async Task Scopes_apply_to_queries_relations_and_aggregates_without_leaking_through_trashed()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            Author.AddGlobalScope("active", a => a.IsActive);
            var budget = 50m;
            Book.AddGlobalScope("active", b => b.Price <= budget);
            var a = await Author.Create(new { Name = "active", Password = "x" });
            var hidden = new Author { Name = "hidden", Password = "x", IsActive = false };
            await hidden.Save();
            await new Book { AuthorId = a.Id, Title = "cheap", Price = 10 }.Save();
            var deleted = new Book { AuthorId = a.Id, Title = "deleted", Price = 20 };
            await deleted.Save();
            await deleted.Delete();
            await new Book { AuthorId = a.Id, Title = "expensive", Price = 100 }.Save();
            Assert.Equal(1, await Author.Query().Count());
            Assert.Equal(2, await Author.WithoutGlobalScope("active").Count());
            Assert.Equal(2, await Book.WithTrashed().Count());
            Assert.Equal(1, await Book.OnlyTrashed().Count());
            Assert.Equal(3, await Book.WithoutGlobalScopes().Count());
            Assert.Equal(3, await Book.WithTrashed().WithoutGlobalScope("active").Count());
            var unscopedAuthor = (await Author.WithoutGlobalScope("active").Where(x => x.Id == a.Id).WithCount(x => x.Books).First())!;
            Assert.Equal(1, unscopedAuthor.GetAttribute<int>("BooksCount")); // removing a parent's scope must not remove its child's same-named scope
            var withoutAll = (await Author.WithoutGlobalScopes().Where(x => x.Id == a.Id).WithCount(x => x.Books).First())!;
            Assert.Equal(1, withoutAll.GetAttribute<int>("BooksCount"));
            var author = (await Author.With(x => x.Books).WithCount(x => x.Books).WithSum(x => x.Books, b => b.Price).First())!;
            Assert.Single(author.Books, b => b.DeletedAt is null && b.Price <= 50);
            Assert.Equal(1, author.GetAttribute<int>("books_count"));
            Assert.Equal(10m, author.GetAttribute<decimal>("BooksSumPrice"));
            Assert.Equal(1, (int)JsonNode.Parse(author.ToJson())!["booksCount"]!);
            await foreach (var streamed in Author.Query().WithCount(x => x.Books).Cursor())
                Assert.Equal(1, streamed.GetAttribute<int>("BooksCount"));
            Assert.Throws<InvalidOperationException>(() => Author.AddGlobalScope("late", x => x.Name != ""));
            budget = 150;
            Assert.Equal(3, await Book.WithTrashed().Count()); // scope parameters are evaluated again, not frozen in the cached EF model
        });
    }

    [Fact]
    public async Task Change_history_quiet_operations_and_per_instance_json_are_independent()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var a = await Author.Create(new { Name = "before", Password = "secret" });
            ((AuthorSettings)a.GetOriginal("Settings")!).Theme = "do not mutate the saved snapshot";
            Assert.Equal("light", ((AuthorSettings)a.GetOriginal("Settings")!).Theme);
            a.Name = "after";
            Assert.Equal("before", a.GetOriginal("name"));
            Assert.True(a.IsDirty());
            await a.Save();
            Assert.True(a.WasChanged("Name"));
            Assert.Equal("after", a.GetChanges()["Name"]);
            Assert.True(a.IsClean());
            var events = Event.Fake();
            await a.Save();
            events.AssertDispatched<Saving<Author>>();
            events.AssertDispatched<Saved<Author>>();
            events.AssertNotDispatched<Updating<Author>>();

            events = Event.Fake();
            a.Password = "quiet-password";
            await a.SaveQuietly();
            Assert.True(Hash.Check("quiet-password", a.Password));
            events.AssertNothingDispatched();
            await Model.WithoutEvents(async () => await new Tag { Name = "quiet" }.Save());
            events.AssertNothingDispatched();
            await new Tag { Name = "audible" }.Save();
            events.AssertDispatched<Created<Tag>>();

            var other = await Author.Create(new { Name = "other", Password = "x" });
            var json = JsonNode.Parse(a.MakeVisible("Password").MakeHidden("Name").Append("NotAppended").ToJson())!;
            Assert.NotNull(json["password"]);
            Assert.Null(json["name"]);
            Assert.Equal("AFTER", (string?)json["notAppended"]);
            var ordinary = JsonNode.Parse(other.ToJson())!;
            Assert.Null(ordinary["password"]);
            Assert.NotNull(ordinary["name"]);
            Assert.Null(ordinary["notAppended"]);
            // A hidden value-type property is left out instead of failing to read as null.
            var hiddenBool = JsonNode.Parse(other.MakeHidden("IsActive").ToJson())!;
            Assert.Null(hiddenBool["isActive"]);
            Assert.NotNull(hiddenBool["name"]);
        });
    }

    [Fact]
    public async Task Deletes_preserve_pending_values_and_follow_model_event_order()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var author = await Author.Create(new { Name = "author", Password = "x" });
            var book = new Book { Title = "original", AuthorId = author.Id };
            await book.Save();
            book.Title = "pending title";
            author.Name = "pending author";
            var events = Event.Fake();
            await book.Delete();
            Assert.Equal("original", await DB.Table("books").Where("id", book.Id).Value("title"));
            Assert.Equal("pending title", book.Title);
            Assert.True(book.IsDirty("Title"));
            Assert.Equal("author", await DB.Table("authors").Where("id", author.Id).Value("name"));
            Assert.Equal(new[] { "deleting", "trashed", "deleted" }, events.All.OfType<IModelEvent>().Select(e => e.Kind));
            await book.Restore();
            Assert.Equal("pending title", await DB.Table("books").Where("id", book.Id).Value("title"));
            events = Event.Fake();
            await book.ForceDelete();
            Assert.Equal(new[] { "forceDeleting", "deleting", "deleted", "forceDeleted" }, events.All.OfType<IModelEvent>().Select(e => e.Kind));
            Assert.False(book.Exists);
            Assert.True(author.IsDirty());
            Assert.Equal("author", await DB.Table("authors").Where("id", author.Id).Value("name"));
        });
    }

    [Fact]
    public async Task Pivot_helpers_preserve_parent_edits_and_expose_extra_columns_and_timestamps()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var a = await Author.Create(new { Name = "author", Password = "x" });
            var book = new Book { Title = "book", AuthorId = a.Id };
            await book.Save();
            var one = await Tag.Create(new { Name = "one" });
            var two = await Tag.Create(new { Name = "two" });
            await book.Load(b => b.Tags);
            var relation = book.ManyToMany(b => b.Tags).WithPivot("Rank");
            book.Title = "pending title";
            await relation.Attach(one.Id, new { Rank = 3 });
            Assert.Equal("book", await DB.Table("books").Where("id", book.Id).Value("title"));
            Assert.Single(book.Tags);
            var attached = Assert.Single(await relation.Get());
            Assert.Equal(3, Convert.ToInt32(attached.Pivot["rank"]));
            Assert.NotNull(attached.Pivot["created_at"]);
            await relation.Attach(one.Id);
            Assert.Equal(1, await DB.Table("book_tag").Count());
            await relation.UpdateExistingPivot(one.Id, new { Rank = 4 });
            await relation.Sync(new[] { two.Id }, new { Rank = 5 });
            Assert.Equal(two.Id, Assert.Single(book.Tags).Id);
            await book.Save();
            Assert.Equal(two.Id, Convert.ToInt64(await DB.Table("book_tag").Value("tag_id")));
            Assert.Equal("pending title", await DB.Table("books").Where("id", book.Id).Value("title"));
            await Assert.ThrowsAsync<ArgumentException>(() => relation.Attach(one.Id, new { book_id = 999 }));
            await relation.Detach();
            Assert.Empty(book.Tags);
            Assert.Equal(0, await DB.Table("book_tag").Count());
        });
    }

    [Fact]
    public async Task Polymorphic_through_and_one_of_many_queries_keep_their_boundaries()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            Model.MorphMap<Author>("author");
            Model.MorphMap<Book>("book");
            var author = await Author.Create(new { Name = "author", Password = "x" });
            var book = new Book { Title = "book", AuthorId = author.Id };
            await book.Save();
            var authors = author.MorphMany<ModelNote>(n => n.SubjectType, n => n.SubjectId);
            var first = await authors.Create(new { Body = "author note" });
            var second = await authors.Create(new { Body = "latest" });
            var books = book.MorphMany<ModelNote>(n => n.SubjectType, n => n.SubjectId);
            var note = await books.Create(new { Body = "book note" });
            note.BookId = book.Id;
            await note.Save();
            Assert.Equal(author.Id, Assert.IsType<Author>(await note.MorphTo(first.SubjectType, first.SubjectId)).Id);
            Assert.Equal(2, await authors.Count());
            Assert.Equal(second.Id, (await authors.LatestOfMany().First())!.Id);
            Assert.Equal(first.Id, (await authors.OldestOfMany().First())!.Id);
            Assert.Equal(second.Id, (await authors.OfMany(n => n.SubjectId).First())!.Id);
            Assert.Equal(note.Id, (await author.HasManyThrough<Book, ModelNote>(b => b.AuthorId, n => n.BookId).First())!.Id);
            Assert.Equal(note.Id, (await author.HasOneThrough<Book, ModelNote>(b => b.AuthorId, n => n.BookId).First())!.Id);
            await Assert.ThrowsAsync<ArgumentException>(() => Model.MorphTo("System.IO.File", 1));
            note.AssociateMorph(n => n.SubjectType, n => n.SubjectId, author);
            await note.Save();
            Assert.Equal(3, await authors.Count());

            var tag = await Tag.Create(new { Name = "polymorphic" });
            var authorTags = author.MorphToMany<Tag>("note_tags", "subject_id", "tag_id", "subject_type").WithPivot("rank").WithTimestamps();
            var bookTags = book.MorphToMany<Tag>("note_tags", "subject_id", "tag_id", "subject_type").WithTimestamps();
            await authorTags.Attach(tag.Id, new { rank = 2 });
            await bookTags.Attach(tag.Id);
            await Assert.ThrowsAsync<ArgumentException>(() => authorTags.UpdateExistingPivot(tag.Id, new Dictionary<string, object?> { ["subject_type "] = "book" }));
            Assert.Single(await authorTags.Get());
            Assert.Single(await tag.MorphedByMany<Author>("note_tags", "tag_id", "subject_id", "subject_type").Get());
            await authorTags.Sync(Array.Empty<long>());
            Assert.Empty(await authorTags.Get());
            Assert.Single(await bookTags.Get());
        });
    }

    [Fact]
    public async Task Model_chunking_and_upserts_use_model_columns_and_database_converters()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            await ManualRecord.Query().Upsert(new[] { new { Id = "a", Name = "A" }, new { Id = "b", Name = "B" }, new { Id = "c", Name = "C" } }, ["Id"]);
            await ManualRecord.Query().Upsert(new { Id = "b", Name = "updated" }, ["Id"], ["Name"]);
            Assert.Equal("updated", (await ManualRecord.FindOrFail("b")).Name);
            var seen = new List<string>();
            await ManualRecord.Query().ChunkById(2, async rows =>
            {
                seen.AddRange(rows.Select(r => r.Id));
                foreach (var row in rows) await row.Delete();
                return true;
            });
            Assert.Equal(new[] { "a", "b", "c" }, seen);
            await Tag.Query().Upsert(new[] { new { Name = "a", Secret = "" }, new { Name = "b", Secret = "" } }, ["Name"]);
            var sizes = new List<int>();
            await Tag.OrderBy(t => t.Id).Chunk(1, rows => { sizes.Add(rows.Count); return Task.FromResult(true); });
            Assert.Equal(new[] { 1, 1 }, sizes);
            var lazy = new List<string>();
            await foreach (var tag in Tag.OrderBy(t => t.Id).Lazy(1)) lazy.Add(tag.Name);
            Assert.Equal(new[] { "a", "b" }, lazy);
            var streamed = new List<string>();
            await foreach (var tag in Tag.OrderBy(t => t.Id).Cursor()) streamed.Add(tag.Name);
            Assert.Equal(lazy, streamed);
            var q = DB.Connection();
            await DB.Statement($"CREATE UNIQUE INDEX authors_name_unique ON {q.Quote("authors")} ({q.Quote("name")})");
            var author = await Author.Create(new { Name = "cast", Password = "secret" });
            await Author.Query().Upsert(new[]
            {
                new { Name = "cast", Password = author.Password, Settings = new AuthorSettings { Theme = "dark" }, IsActive = true },
                new { Name = "cast-inserted", Password = author.Password, Settings = new AuthorSettings { Theme = "blue" }, IsActive = true },
            }, ["Name"], ["Settings"]);
            Assert.Equal("dark", (await author.Fresh())!.Settings.Theme);
            var inserted = await Author.Where(a => a.Name == "cast-inserted").FirstOrFail();
            Assert.True(inserted.Id > 0);
            Assert.NotEqual(author.Id, inserted.Id);
            Assert.Equal("blue", inserted.Settings.Theme);
            Assert.Equal(2, await Author.Query().Count());
        });
    }
}
