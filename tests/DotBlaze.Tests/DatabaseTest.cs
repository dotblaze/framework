using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using DotBlaze.Support;

namespace DotBlaze.Tests;

public class NamingTest
{
    [Theory]
    [InlineData("FirstName", "first_name")]
    [InlineData("UserId", "user_id")]
    [InlineData("HTMLParser", "html_parser")]
    [InlineData("Id", "id")]
    public void Snake(string input, string expected) => Assert.Equal(expected, Naming.Snake(input));

    [Theory]
    [InlineData("user", "users")]
    [InlineData("category", "categories")]
    [InlineData("box", "boxes")]
    [InlineData("day", "days")]
    public void Plural_and_singular_roundtrip(string singular, string plural)
    {
        Assert.Equal(plural, Naming.Plural(singular));
        Assert.Equal(singular, Naming.Singular(plural));
    }
}

[Collection("database")]
public class DatabaseTest
{
    [Fact]
    public async Task Migrations_run_rollback_and_report_status()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var migrator = ServiceScope.Current.GetRequiredService<Migrator>();
            Assert.All(await migrator.Status(), s => Assert.NotNull(s.Batch));
            Assert.Empty(await migrator.Migrate());

            var rolledBack = await migrator.Rollback();
            Assert.Equal(["2026_12_01_000001_create_prunable_tables", "2026_11_27_000004_create_ai_conversations_table", "2026_01_01_000002_create_members_and_notifications_tables", "2026_01_01_000001_create_jobs_table", "2026_01_01_000000_create_test_tables", "2026_01_01_000000_create_parcels_table"], rolledBack);
            Assert.All(await migrator.Status(), s => Assert.Null(s.Batch));

            Assert.Equal(6, (await migrator.Migrate()).Count);
        });
    }

    [Fact]
    public async Task Crud_mass_assignment_timestamps_and_dirty_tracking()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var author = await Author.Create(new { Name = "Ali", Password = "secret-pass", IsActive = false });
            Assert.True(author.Id > 0);
            Assert.True(author.IsActive);                 // IsActive is not [Fillable]: ignored
            Assert.NotNull(author.CreatedAt);
            Assert.Equal(author.CreatedAt, author.UpdatedAt);

            var found = await Author.FindOrFail(author.Id);
            found.Name = "Ali Updated";
            Assert.True(found.IsDirty(nameof(Author.Name)));
            Assert.False(found.IsDirty(nameof(Author.Password)));
            await found.Save();
            Assert.False(found.IsDirty());

            await found.Update(new { name = "snake_case key" });   // keys match case/underscore-insensitively
            Assert.Equal("snake_case key", (await Author.Find(author.Id))!.Name);

            await Assert.ThrowsAsync<MassAssignmentException>(() => Locked.Create(new { Name = "x" }));
            await Assert.ThrowsAsync<ModelNotFoundException>(() => Author.FindOrFail(999_999));

            await found.Delete();
            Assert.Null(await Author.Find(author.Id));
        });
    }

    [Fact]
    public async Task Guarded_allows_everything_else()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var tag = await Tag.Create(new { Name = "csharp", Secret = "nope" });
            Assert.Equal("csharp", tag.Name);
            Assert.Equal("", tag.Secret);
        });
    }

    [Fact]
    public async Task Casts_hash_once_and_json_detects_inner_changes()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var author = await Author.Create(new { Name = "A", Password = "plain-password" });
            Assert.True(Hash.Check("plain-password", author.Password));

            var hashed = author.Password;
            author.Name = "B";
            await author.Save();
            Assert.Equal(hashed, (await Author.Find(author.Id))!.Password);   // not hashed twice

            author.Settings.Theme = "dark";                                      // change inside the JSON object
            await author.Save();
            var fresh = await Author.Query().AsNoTracking().Where(a => a.Id == author.Id).First();
            Assert.Equal("dark", fresh!.Settings.Theme);
        });
    }

    [Fact]
    public async Task Queries_scopes_relations_and_pagination()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var ali = await Author.Create(new { Name = "Ali", Password = "x" });
            var budi = await Author.Create(new { Name = "Budi", Password = "x" });
            budi.IsActive = false;
            await budi.Save();

            for (var i = 1; i <= 5; i++)
            {
                var book = new Book { AuthorId = ali.Id, Title = $"Book {i}", Price = i * 10 };
                await book.Save();
            }

            Assert.Equal(["Ali"], (await Author.Scope(Author.Active).Get()).Pluck(a => a.Name));

            var withBooks = await Author.With(a => a.Books).Where(a => a.Id == ali.Id).First();
            Assert.Equal(5, withBooks!.Books.Count);

            var book1 = await Book.Where(b => b.Title == "Book 1").First();
            await book1!.Load(b => b.Author);
            Assert.Equal("Ali", book1.Author!.Name);

            var page = await Book.OrderByDesc(b => b.Price).Paginate(perPage: 2, page: 2);
            Assert.Equal(5, page.Total);
            Assert.Equal(3, page.LastPage);
            Assert.Equal(["Book 3", "Book 2"], page.Items.Pluck(b => b.Title));
            Assert.True(page.HasMorePages);

            Assert.Equal(5, await Book.Query().Count());
            Assert.Equal([10m, 20m], await Book.OrderBy(b => b.Price).Take(2).Pluck(b => b.Price));
        });
    }

    [Fact]
    public async Task Many_to_many_uses_laravel_pivot_names()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var author = await Author.Create(new { Name = "A", Password = "x" });
            var book = new Book { AuthorId = author.Id, Title = "T" };
            book.Tags.Add(new Tag { Name = "one" });
            book.Tags.Add(new Tag { Name = "two" });
            await book.Save();

            var rows = await DB.Table("book_tag").Where("book_id", book.Id).Count();
            Assert.Equal(2, rows);

            // Attach/detach on an existing, otherwise unchanged model is saved too.
            book.Tags.RemoveAt(0);
            book.Tags.Add(new Tag { Name = "three" });
            await book.Save();
            Assert.Equal(2, await DB.Table("book_tag").Where("book_id", book.Id).Count());
            Assert.Equal(3, await Tag.Query().Count());
            var loaded = await Book.With(b => b.Tags).Where(b => b.Id == book.Id).First();
            Assert.Equal(["three", "two"], loaded!.Tags.Select(t => t.Name).Order(StringComparer.Ordinal));
        });
    }

    [Fact]
    public async Task Soft_deletes()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var author = await Author.Create(new { Name = "A", Password = "x" });
            var book = new Book { AuthorId = author.Id, Title = "T" };
            await book.Save();

            book.Status = BookStatus.Published;
            await book.Save();
            Assert.Equal("Published", (await DB.Table("books").Where("id", book.Id).First())!["status"]);   // built-in EF converter as a cast

            await book.Delete();
            Assert.True(book.Trashed());
            Assert.Null(await Book.Find(book.Id));
            Assert.NotNull(await Book.WithTrashed().Find(book.Id));
            Assert.Single(await Book.OnlyTrashed().Get());

            await book.Restore();
            Assert.NotNull(await Book.Find(book.Id));

            await book.ForceDelete();
            Assert.Null(await Book.WithTrashed().Find(book.Id));
        });
    }

    [Fact]
    public async Task Json_hides_hidden_and_includes_only_appended_computed_properties()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var author = await Author.Create(new { Name = "Ali", Password = "x" });
            var json = JsonNode.Parse(author.ToJson())!.AsObject();

            Assert.False(json.ContainsKey("password"));
            Assert.False(json.ContainsKey("notAppended"));
            Assert.Equal("Ali (0)", (string?)json["display"]);
            Assert.Equal("Ali", (string?)json["name"]);
        });
    }

    [Fact]
    public async Task Model_events_are_dispatched()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var events = Event.Fake();
            var author = await Author.Create(new { Name = "A", Password = "x" });
            author.Name = "B";
            await author.Save();
            await author.Delete();

            events.AssertDispatched<Creating<Author>>();
            events.AssertDispatched<Created<Author>>(e => e.Model.Id == author.Id);
            events.AssertDispatched<Updated<Author>>(e => e.Model.Name == "B");
            events.AssertDispatched<Deleted<Author>>();
        });
    }

    [Fact]
    public async Task Db_facade_raw_table_builder_and_transactions()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            await DB.Table("authors").Insert(new { name = "Raw", password = "x", settings = "{}", is_active = true });
            await DB.Table("authors").Insert(new { name = "Other", password = "x", settings = "{}", is_active = false });

            Assert.Equal(1, await DB.Table("authors").Where("is_active", true).Count());
            Assert.Equal(1, await DB.Table("authors").Where("name", "like", "Ra%").Update(new { name = "Renamed" }));
            Assert.Equal("Renamed", (await DB.Table("authors").Where("is_active", true).First())!["name"]);

            // Quoted identifiers: Oracle folds unquoted names to upper case.
            var q = DB.Connection();
            var rows = await DB.Select<AuthorRow>($"SELECT {q.Quote("id")}, {q.Quote("name")}, {q.Quote("is_active")} FROM {q.Quote("authors")} WHERE {q.Quote("name")} = {{0}}", "Renamed");
            Assert.Equal("Renamed", Assert.Single(rows).Name);
            Assert.True(rows[0].IsActive);

            await Assert.ThrowsAsync<InvalidOperationException>(() => DB.Transaction(async () =>
            {
                await DB.Table("authors").Where("name", "Other").Delete();
                throw new InvalidOperationException("roll back");
            }));
            Assert.True(await DB.Table("authors").Where("name", "Other").Exists());

            Assert.Throws<ArgumentException>(() => DB.Table("authors").Where("name", "; drop", "x"));
        });
    }

    public sealed class AuthorRow
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public bool IsActive { get; set; }
    }

    [Fact]
    public async Task Schema_checker_reports_models_without_tables()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var problems = await ServiceScope.Current.GetRequiredService<SchemaChecker>().Problems();
            Assert.Equal("orphan_rows", Assert.Single(problems, p => p.Contains("orphan_rows")).Split('\'')[1]);
            Assert.DoesNotContain(problems, p => p.Contains("authors") || p.Contains("book_tag"));
        });
    }
}

[Collection("database")]
public class SeederTest
{
    [Fact]
    public async Task Runs_database_seeder_and_called_seeders_or_a_named_one()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var runner = ServiceScope.Current.GetRequiredService<SeederRunner>();

            Assert.Equal(typeof(DatabaseSeeder).FullName, await runner.Run());
            Assert.Equal("Seeded book", (await Book.With(b => b.Author).First())!.Title);

            await runner.Run(nameof(BookSeeder));
            Assert.Equal(2, await Book.Query().Count());

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => runner.Run("MissingSeeder"));
            Assert.Contains("Seeder 'MissingSeeder' not found", error.Message);
        });
    }
}
