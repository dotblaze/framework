# Testing: Getting Started

- [Introduction](#introduction)
- [Creating a Test Project](#creating-a-test-project)
- [The Application Fixture](#the-application-fixture)
- [Writing Tests](#writing-tests)
    - [HTTP Tests](#http-tests)
    - [Testing Code Outside a Request](#testing-code-outside-a-request)
- [Running Tests](#running-tests)
    - [Running Tests in Parallel](#running-tests-in-parallel)
    - [Testing Against Other Databases](#testing-against-other-databases)
- [Not Yet Available](#not-yet-available)

<a name="introduction"></a>

## Introduction

DotBlaze apps are tested with standard .NET tools: [xUnit](https://xunit.net/) and ASP.NET Core's `WebApplicationFactory`, which boots the whole application in memory. On top of that, DotBlaze's facades have fakes (`Queue.Fake()`, `Event.Fake()`, ...) that record what your code did instead of doing it.

The examples on these pages come from `tests/SampleApp.Tests`, the test suite of the sample blog in the DotBlaze repository.

<a name="creating-a-test-project"></a>

## Creating a Test Project

Create an xUnit project next to the app and reference the app and `Microsoft.AspNetCore.Mvc.Testing`:

```shell
dotnet new xunit -o tests/App.Tests
dotnet add tests/App.Tests reference App.csproj
dotnet add tests/App.Tests package Microsoft.AspNetCore.Mvc.Testing
```

`WebApplicationFactory<Program>` needs to see the app's `Program` class. DotBlaze's `Program.cs` ends with a partial declaration for exactly this reason:

```csharp
var app = DotBlaze.Application.Create(args);
app.Run();

public partial class Program;
```

<a name="the-application-fixture"></a>

## The Application Fixture

The fixture boots the app once per test class, points it at a fresh SQLite database in a temporary directory, and migrates that database before the first test:

```csharp
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using DotBlaze;

public sealed class BlogApp : WebApplicationFactory<Program>, IAsyncLifetime
{
    readonly string dir = Directory.CreateTempSubdirectory("dotblaze-sample-").FullName;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("database:default", Environment.GetEnvironmentVariable("DOTBLAZE_TEST_DB") ?? "sqlite");
        builder.UseSetting("database:connections:sqlite:database", Path.Combine(dir, "test.db"));
        builder.UseSetting("hashing:iterations", "1000");
        builder.UseSetting("queue:default", "sync");
    }

    public Task InitializeAsync() =>
        ServiceScope.Run(Services, () => ServiceScope.Current.GetRequiredService<Migrator>().Fresh());

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;

    public HttpClient Browser() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
}
```

- `UseSetting` overrides any value from `config/*.json` for the test run, using `:` between levels.
- A lower `hashing:iterations` keeps password hashing fast in tests.
- The `sync` queue driver runs jobs during the request, so their effects are visible right away.
- `Browser()` returns a client that keeps cookies between requests and does not follow redirects, so tests can assert on them.

Test classes receive the fixture through `IClassFixture<T>`:

```csharp
public class HomePageTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Home_renders_layout_view_and_config()
    {
        var html = await app.Browser().GetStringAsync("/");

        Assert.Contains("Welcome to SampleApp", html);
        Assert.Contains("<title>Home · SampleApp</title>", html);
    }
}
```

<a name="writing-tests"></a>

## Writing Tests

<a name="http-tests"></a>

### HTTP Tests

Most tests send requests to the app and check the response, see [HTTP Tests](http-tests.md).

<a name="testing-code-outside-a-request"></a>

### Testing Code Outside a Request

Models, facades, jobs, and seeders need an active service scope. In a test, open one on the fixture's services with `ServiceScope.Run`:

```csharp
[Fact]
public async Task Latest_scope_orders_newest_first()
{
    await ServiceScope.Run(app.Services, async () =>
    {
        var user = await User.Create(new { Name = "Ali", Email = "scope@example.com", Password = "password123" });
        await new Post { UserId = user.Id, Title = "First" }.Save();
        await new Post { UserId = user.Id, Title = "Second" }.Save();

        var titles = (await Post.Scope(Post.Latest).Get()).Pluck(p => p.Title);
        Assert.Equal("Second", titles.First());
    });
}
```

See [Database Testing](database-testing.md) for more, and [Fakes](mocking.md) for replacing the queue, events, logging, HTTP client, and storage.

<a name="running-tests"></a>

## Running Tests

```shell
dotnet test
```

<a name="running-tests-in-parallel"></a>

### Running Tests in Parallel

xUnit runs test classes in parallel. With one temporary SQLite file per fixture, that is safe. Facade fakes are stored per async flow, so two tests faking the same facade at the same time do not see each other's records.

When test classes share one database server (see below), put them in a collection with parallelization turned off:

```csharp
[CollectionDefinition("app", DisableParallelization = true)]
public sealed class AppCollection;

[Collection("app")]
public class BlogFlowTest(BlogApp app) : IClassFixture<BlogApp>
{
    // ...
}
```

<a name="testing-against-other-databases"></a>

### Testing Against Other Databases

The fixture above reads the driver from the `DOTBLAZE_TEST_DB` environment variable. Connection settings for other drivers come from environment variables, which override `config/database.json`:

```shell
DOTBLAZE_TEST_DB=pgsql \
database__connections__pgsql__host=localhost \
database__connections__pgsql__password=secret \
dotnet test
```

> [!WARNING]
> `Migrator.Fresh()` drops every table on the default connection. Point tests at a database that exists only for testing.

<a name="not-yet-available"></a>

## Not Yet Available

The Laravel-style testing helpers (`$this->actingAs($user)`, `$this->post(...)->assertRedirect(...)`, `RefreshDatabase`, `assertDatabaseHas`) are planned for a `DotBlaze.Testing` package but not built yet; no roadmap phase is assigned. Until then, use `WebApplicationFactory` and the helpers shown in [HTTP Tests](http-tests.md) and [Database Testing](database-testing.md).
