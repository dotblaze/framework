using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;

namespace DotBlaze.Tests;

/// <summary>
/// DotBlaze services without a web host, with a fresh database migrated from the migrations in this assembly.
/// Driver: env DOTBLAZE_TEST_DB (sqlite by default); connection settings come from env vars,
/// e.g. database__connections__pgsql__host (see CI).
/// </summary>
public sealed class TestApp
{
    public IServiceProvider Services { get; }

    TestApp(IServiceProvider services) => Services = services;

    public static string Driver => Environment.GetEnvironmentVariable("DOTBLAZE_TEST_DB") ?? "sqlite";

    public static async Task<TestApp> Create(Dictionary<string, string?>? settings = null, Action<IServiceCollection>? configure = null)
    {
        var dir = Directory.CreateTempSubdirectory("dotblaze-test-").FullName;
        var values = new Dictionary<string, string?>
        {
            ["database:default"] = Driver,
            ["database:connections:sqlite:driver"] = "sqlite",
            ["database:connections:sqlite:database"] = Path.Combine(dir, "test.db"),
            ["hashing:iterations"] = "1000",
            ["queue:default"] = "database",
            ["queue:connections:database:driver"] = "database",
            ["queue:connections:sync:driver"] = "sync",
            ["app:name"] = "TestApp",
            ["app:url"] = "https://example.test",
            ["mail:default"] = "array",
            ["mail:from:address"] = "hello@example.test",
        };
        foreach (var (k, v) in settings ?? []) values[k] = v;

        var config = new ConfigurationBuilder().AddInMemoryCollection(values).AddEnvironmentVariables().Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { ContentRootPath = dir, ApplicationName = "DotBlaze.Tests", EnvironmentName = "Development" });
        services.AddLogging();
        Application.AddCore(services, config, typeof(TestApp).Assembly, dir);
        configure?.Invoke(services);

        var app = new TestApp(services.BuildServiceProvider());
        await app.Run(() => ServiceScope.Current.GetRequiredService<Migrator>().Fresh());
        return app;
    }

    public Task Run(Func<Task> work) => ServiceScope.Run(Services, work);

    public async Task<T> Run<T>(Func<Task<T>> work)
    {
        T result = default!;
        await ServiceScope.Run(Services, async () => result = await work());
        return result;
    }
}

/// <summary>Tests that share one database server run one at a time.</summary>
[CollectionDefinition("database", DisableParallelization = true)]
public sealed class DatabaseCollection;

// ---- test models ----

public class Author : Model<Author>
{
    public long Id { get; set; }
    [Fillable] public string Name { get; set; } = "";
    [Fillable, Hidden, Cast(typeof(Hashed))] public string Password { get; set; } = "";
    [Fillable, Cast(typeof(JsonCast<AuthorSettings>))] public AuthorSettings Settings { get; set; } = new();
    public bool IsActive { get; set; } = true;
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public List<Book> Books { get; set; } = [];

    [Appends] public string Display => $"{Name} ({Books.Count})";
    public string NotAppended => Name.ToUpperInvariant();

    public static Query<Author> Active(Query<Author> q) => q.Where(a => a.IsActive);
}

public class AuthorSettings
{
    public string Theme { get; set; } = "light";
}

public class Book : Model<Book>, ISoftDeletes
{
    public long Id { get; set; }
    public long AuthorId { get; set; }
    [Fillable] public string Title { get; set; } = "";
    [Fillable] public decimal Price { get; set; }
    public DateTime? DeletedAt { get; set; }
    [Cast(typeof(Microsoft.EntityFrameworkCore.Storage.ValueConversion.EnumToStringConverter<BookStatus>))]
    public BookStatus Status { get; set; } = BookStatus.Draft;

    public Author? Author { get; set; }
    [PivotColumn("Rank", typeof(int)), PivotTimestamps]
    public List<Tag> Tags { get; set; } = [];
}

public enum BookStatus { Draft, Published }

public class Tag : Model<Tag>
{
    public long Id { get; set; }
    [Guarded] public string Secret { get; set; } = "";
    public string Name { get; set; } = "";
    public List<Book> Books { get; set; } = [];
}

/// <summary>No [Fillable]/[Guarded]: mass assignment must be refused.</summary>
[ObservedBy(typeof(LockedObserver))]
public class Locked : Model<Locked>
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>Model without a migration: db:check must report it.</summary>
[Table("orphan_rows")]
public class Orphan : Model<Orphan>
{
    public long Id { get; set; }
}

[Migration("2026_01_01_000000_create_test_tables")]
public class CreateTestTables : Migration
{
    public override void Up()
    {
        Schema.Create("authors", t =>
        {
            t.Id();
            t.String("name");
            t.String("password");
            t.Text("settings");
            t.Boolean("is_active").Default(true);
            t.Timestamps();
        });
        Schema.Create("books", t =>
        {
            t.Id();
            t.ForeignId("author_id").Constrained().CascadeOnDelete();
            t.String("title").Index();
            t.Decimal("price", 10, 2);
            t.String("status", 20).Default("Draft");
            t.SoftDeletes();
        });
        Schema.Create("tags", t =>
        {
            t.Id();
            t.String("secret");
            t.String("name").Unique();
        });
        Schema.Create("book_tag", t =>
        {
            t.ForeignId("book_id").Constrained().CascadeOnDelete();
            t.ForeignId("tag_id").Constrained().CascadeOnDelete();
            t.Primary("book_id", "tag_id");
            t.Integer("rank").Default(0);
            t.Timestamps();
        });
        Schema.Create("lockeds", t =>
        {
            t.Id();
            t.String("name");
        });
        Schema.Create("manual_records", t =>
        {
            t.String("id", 40);
            t.Primary("id");
            t.String("name");
            t.String("code").Default("");
        });
        Schema.Create("model_notes", t =>
        {
            t.Id();
            t.ForeignId("book_id").Nullable().Constrained("books").CascadeOnDelete();
            t.String("body");
            t.String("subject_type");
            t.BigInteger("subject_id");
        });
        Schema.Create("note_tags", t =>
        {
            t.String("subject_type", 40);
            t.BigInteger("subject_id");
            t.ForeignId("tag_id").Constrained("tags").CascadeOnDelete();
            t.Integer("rank").Default(0);
            t.Timestamps();
            t.Primary("subject_type", "subject_id", "tag_id");
        });
    }

    public override void Down()
    {
        Schema.DropIfExists("note_tags");
        Schema.DropIfExists("model_notes");
        Schema.DropIfExists("manual_records");
        Schema.DropIfExists("lockeds");
        Schema.DropIfExists("book_tag");
        Schema.DropIfExists("tags");
        Schema.DropIfExists("books");
        Schema.DropIfExists("authors");
    }
}

[Migration("2026_01_01_000001_create_jobs_table")]
public class CreateJobsTable : Migration
{
    public override void Up()
    {
        Schema.Create("jobs", t =>
        {
            t.Id();
            t.String("queue").Index();
            t.Text("payload");
            t.Integer("attempts");
            t.BigInteger("reserved_at").Nullable();
            t.BigInteger("available_at");
            t.BigInteger("created_at");
        });
        Schema.Create("failed_jobs", t =>
        {
            t.Id();
            t.String("uuid").Unique();
            t.Text("connection");
            t.Text("queue");
            t.Text("payload");
            t.Text("exception");
            t.DateTime("failed_at");
        });

        Schema.Create("job_batches", t =>
        {
            t.String("id", 36);
            t.String("name");
            t.Integer("total_jobs");
            t.Integer("pending_jobs");
            t.Integer("failed_jobs");
            t.Text("failed_job_ids");
            t.Text("options");
            t.BigInteger("cancelled_at").Nullable();
            t.BigInteger("created_at");
            t.BigInteger("finished_at").Nullable();
            t.Primary("id");
        });

        Schema.Create("cache", t =>
        {
            t.String("key");
            t.Text("value");
            t.BigInteger("expiration").Index();
            t.Primary("key");
        });

        Schema.Create("cache_locks", t =>
        {
            t.String("key");
            t.String("owner");
            t.BigInteger("expiration").Index();
            t.Primary("key");
        });
    }

    public override void Down()
    {
        Schema.DropIfExists("cache_locks");
        Schema.DropIfExists("cache");
        Schema.DropIfExists("job_batches");
        Schema.DropIfExists("failed_jobs");
        Schema.DropIfExists("jobs");
    }
}

// ---- test seeders ----

public class DatabaseSeeder : Seeder
{
    public override async Task Run()
    {
        await Author.Create(new { Name = "Seeded", Password = "x" });
        await Call<BookSeeder>();
    }
}

public class BookSeeder : Seeder
{
    public override async Task Run()
    {
        var author = await Author.Where(a => a.Name == "Seeded").FirstOrFail();
        await new Book { AuthorId = author.Id, Title = "Seeded book" }.Save();
    }
}
