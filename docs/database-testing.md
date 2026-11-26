# Database Testing

- [Introduction](#introduction)
- [Resetting the Database](#resetting-the-database)
- [Creating Test Data](#creating-test-data)
- [Running Seeders](#running-seeders)
- [Available Assertions](#available-assertions)
- [Running Queued Jobs](#running-queued-jobs)
- [Not Yet Available](#not-yet-available)

<a name="introduction"></a>

## Introduction

Database tests run your migrations against a throwaway database, create the data each test needs, and check what ended up in the tables. DotBlaze has no special test base class for this yet; the `BlogApp` fixture from [Testing: Getting Started](testing.md#the-application-fixture) and `ServiceScope.Run` cover it.

<a name="resetting-the-database"></a>

## Resetting the Database

The fixture gives each test class its own SQLite file in a new temporary directory, and runs `Migrator.Fresh()` before the first test of the class. `Fresh` drops every table and runs all migrations, like `migrate:fresh`:

```csharp
public sealed class BlogApp : WebApplicationFactory<Program>, IAsyncLifetime
{
    readonly string dir = Directory.CreateTempSubdirectory("dotblaze-sample-").FullName;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("database:default", Environment.GetEnvironmentVariable("DOTBLAZE_TEST_DB") ?? "sqlite");
        builder.UseSetting("database:connections:sqlite:database", Path.Combine(dir, "test.db"));
        // ...
    }

    public Task InitializeAsync() =>
        ServiceScope.Run(Services, () => ServiceScope.Current.GetRequiredService<Migrator>().Fresh());

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;
}
```

The database is shared by the tests in one class and is not reset between them. Write tests that do not depend on each other's rows, for example by using unique email addresses. When you need a clean database per test, call `Fresh()` again at the start of the test, or give the test its own fixture.

The `Migrator` service also has `Migrate()`, `Rollback(all: false)`, and `Status()`, which you can call the same way to test migrations themselves.

<a name="creating-test-data"></a>

## Creating Test Data

Open a service scope on the fixture's services and use your models as usual:

```csharp
[Fact]
public async Task Deleting_a_user_deletes_their_posts()
{
    await ServiceScope.Run(app.Services, async () =>
    {
        var user = await User.Create(new { Name = "Ali", Email = "cascade@example.com", Password = "password123" });
        await new Post { UserId = user.Id, Title = "Hello", Body = "..." }.Save();

        await user.Delete();

        Assert.False(await Post.Where(p => p.UserId == user.Id).Exists());
    });
}
```

Each `ServiceScope.Run` is its own scope, like a separate request: models loaded in one are not tracked in the next.

Data created in a scope is visible to requests made afterwards with `app.Browser()`, since both use the same database.

<a name="running-seeders"></a>

## Running Seeders

Resolve `SeederRunner` and call `Run`, with no argument for `DatabaseSeeder` or with a seeder's class name:

```csharp
await ServiceScope.Run(app.Services, async () =>
{
    var seeders = ServiceScope.Current.GetRequiredService<SeederRunner>();

    await seeders.Run();   // DatabaseSeeder, which calls PostSeeder
    Assert.Equal(12, await Post.Where(p => p.Title.StartsWith("Sample post")).Count());

    await seeders.Run("PostSeeder");   // one seeder by class name
    Assert.Equal(24, await Post.Where(p => p.Title.StartsWith("Sample post")).Count());
});
```

`Run` returns the full name of the seeder that ran, and throws an `InvalidOperationException` when the name is unknown or ambiguous.

<a name="available-assertions"></a>

## Available Assertions

There are no `assertDatabaseHas`-style helpers yet. Query the table and use xUnit's assertions, through a model or the [query builder](queries.md):

```csharp
await ServiceScope.Run(app.Services, async () =>
{
    // Like assertDatabaseHas('users', ['email' => 'ali@example.com'])
    Assert.True(await User.Where(u => u.Email == "ali@example.com").Exists());

    // Like assertDatabaseMissing / assertDatabaseCount
    Assert.False(await DB.Table("posts").Where("title", "Deleted").Exists());
    Assert.Equal(2, await DB.Table("book_tag").Where("book_id", book.Id).Count());

    // Like assertSoftDeleted
    Assert.True((await Book.WithTrashed().FindOrFail(book.Id)).Trashed());
});
```

<a name="running-queued-jobs"></a>

## Running Queued Jobs

The fixture uses the `sync` queue driver, so jobs run during the request. To test the `database` driver, set `queue:default` to `database` in the fixture (the `jobs` and `failed_jobs` migration must be part of your app) and process jobs with the `Worker` service (`RunNext` throws an `InvalidOperationException` on a connection whose driver is not `database`). `RunNext` processes one job from a queue in its own scope and returns `false` when the queue is empty:

```csharp
var worker = app.Services.GetRequiredService<Worker>();

while (await worker.RunNext("default")) { }
```

Jobs that fail permanently end up in `failed_jobs`, which you can check with `DB.Table("failed_jobs")`.

<a name="not-yet-available"></a>

## Not Yet Available

- **Model factories** are not built yet. Create records with `Model.Create` or a small helper method in your test project.
- There is no `RefreshDatabase`/`DatabaseTransactions` trait and no database assertion helpers; these are planned for the `DotBlaze.Testing` package.
