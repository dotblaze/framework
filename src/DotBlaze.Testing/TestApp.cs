using DotBlaze.Support;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Testing;

/// <summary>
/// Your DotBlaze application in memory, for HTTP and database tests (a <see cref="WebApplicationFactory{TEntryPoint}"/>).
/// <code>
/// public class PostTest(TestApp&lt;Program&gt; app) : IClassFixture&lt;TestApp&lt;Program&gt;&gt;
/// {
///     [Fact]
///     public async Task Authors_can_publish()
///     {
///         await app.RefreshDatabase();
///         var user = await app.Run(() => User.Factory().Create());
///
///         var response = await app.Client().ActingAs(user).Post("/posts", new { Title = "Hello", Body = "World" });
///
///         response.AssertRedirect("/posts/1").AssertSessionHas("status");
///         await app.AssertDatabaseHas("posts", new { title = "Hello" });
///     }
/// }
/// </code>
/// Defaults for tests: the <c>Testing</c> environment, a fresh SQLite database file per instance, the <c>array</c> mailer,
/// the <c>sync</c> queue, the <c>memory</c> cache, and cheap password hashing. Change them in <see cref="Settings"/>.
/// Fakes made in a test (<c>Mail.Fake()</c>, <c>Queue.Fake()</c>, ...) also apply to the requests the test sends.
/// </summary>
public class TestApp<TProgram> : WebApplicationFactory<TProgram> where TProgram : class
{
    readonly string directory = Directory.CreateTempSubdirectory("dotblaze-test-").FullName;

    /// <summary>Configuration for the tests, as <c>section:key</c> → value. Override and call the base to change it.</summary>
    protected virtual void Settings(IDictionary<string, string?> settings)
    {
        settings["database:default"] = "sqlite";
        settings["database:connections:sqlite:driver"] = "sqlite";
        settings["database:connections:sqlite:database"] = Path.Combine(directory, "testing.db");
        settings["mail:default"] = "array";
        settings["queue:default"] = "sync";
        settings["cache:default"] = "memory";
        settings["hashing:iterations"] = "1000";
        settings["app:url"] = "http://localhost";
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        var settings = new Dictionary<string, string?>();
        Settings(settings);
        foreach (var (key, value) in settings) builder.UseSetting(key, value);

        builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, TestingEndpoints>());
    }

    protected override Microsoft.Extensions.Hosting.IHost CreateHost(Microsoft.Extensions.Hosting.IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        // Run requests in the test's execution context, so AsyncLocal fakes (Mail.Fake(), ...) reach them.
        if (host.Services.GetService<Microsoft.AspNetCore.Hosting.Server.IServer>() is TestServer server) server.PreserveExecutionContext = true;
        return host;
    }

    /// <summary>A new browser: its own cookies, no automatic redirects, and CSRF tokens handled for you.</summary>
    public TestClient Client() => TestClient.For(this, CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }));

    /// <summary>Run code with the application's services and facades (models, DB, ...), like inside a request.</summary>
    public Task Run(Func<Task> work) => ServiceScope.Run(Services, work);

    public async Task<T> Run<T>(Func<Task<T>> work)
    {
        T result = default!;
        await ServiceScope.Run(Services, async () => result = await work());
        return result;
    }

    /// <summary>Drop every table and run the migrations again (Laravel's RefreshDatabase).</summary>
    public Task RefreshDatabase() => Run(() => ServiceScope.Current.GetRequiredService<Migrator>().Fresh());

    // ---- database assertions ----

    public async Task AssertDatabaseHas(string table, object conditions, string? connection = null)
    {
        var count = await Run(() => Where(table, conditions, connection));
        if (count == 0) throw new AssertionFailedException($"Failed asserting that table [{table}] has a row matching {Describe(conditions)}.{await Sample(table, connection)}");
    }

    public async Task AssertDatabaseMissing(string table, object conditions, string? connection = null)
    {
        var count = await Run(() => Where(table, conditions, connection));
        if (count > 0) throw new AssertionFailedException($"Failed asserting that table [{table}] has no row matching {Describe(conditions)}; found {count}.");
    }

    public async Task AssertDatabaseCount(string table, long expected, string? connection = null)
    {
        var count = await Run(() => DB.Connection(connection).Table(table).Count());
        if (count != expected) throw new AssertionFailedException($"Failed asserting that table [{table}] has {expected} rows; it has {count}.");
    }

    public Task AssertDatabaseEmpty(string table, string? connection = null) => AssertDatabaseCount(table, 0, connection);

    /// <summary>The model's row exists (by its key).</summary>
    public async Task AssertModelExists<T>(T model) where T : Model<T>, new()
    {
        if (!await Run(() => Model<T>.WithTrashed().Find(model.GetKey()!).ContinueWith(t => t.Result is not null)))
            throw new AssertionFailedException($"Failed asserting that {typeof(T).Name} {model.GetKey()} exists in the database.");
    }

    /// <summary>The model's row is gone (soft-deleted rows still count as existing).</summary>
    public async Task AssertModelMissing<T>(T model) where T : Model<T>, new()
    {
        if (await Run(() => Model<T>.WithTrashed().Find(model.GetKey()!).ContinueWith(t => t.Result is not null)))
            throw new AssertionFailedException($"Failed asserting that {typeof(T).Name} {model.GetKey()} is missing from the database.");
    }

    public async Task AssertSoftDeleted<T>(T model) where T : Model<T>, ISoftDeletes, new()
    {
        var found = await Run(() => Model<T>.WithTrashed().Find(model.GetKey()!));
        if (found is not { DeletedAt: not null })
            throw new AssertionFailedException($"Failed asserting that {typeof(T).Name} {model.GetKey()} is soft deleted.");
    }

    public async Task AssertNotSoftDeleted<T>(T model) where T : Model<T>, ISoftDeletes, new()
    {
        var found = await Run(() => Model<T>.WithTrashed().Find(model.GetKey()!));
        if (found is not { DeletedAt: null })
            throw new AssertionFailedException($"Failed asserting that {typeof(T).Name} {model.GetKey()} exists and is not soft deleted.");
    }

    static async Task<long> Where(string table, object conditions, string? connection)
    {
        var db = DB.Connection(connection);
        var lobs = await db.LobColumns(table);
        var query = db.Table(table);
        foreach (var (column, value) in Naming.ToDictionary(conditions))
            if (value is string text && text.Length > 0 && lobs.Contains(column)) query.WhereText(column, text);
            else query.Where(column, value);
        return await query.Count();
    }

    async Task<string> Sample(string table, string? connection)
    {
        var rows = await Run(() => DB.Connection(connection).Table(table).Limit(3).Get());
        return rows.Count == 0 ? " The table is empty." : "\nFound: " + string.Join("\n       ", rows.Select(r => JsonSerializer.Serialize(r)));
    }

    static string Describe(object conditions) => JsonSerializer.Serialize(Naming.ToDictionary(conditions));

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { Directory.Delete(directory, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Endpoints only the test application has: log a user in, tell who is logged in, and hand out a CSRF token.</summary>
internal sealed class TestingEndpoints : IStartupFilter
{
    public const string Login = "/_dotblaze/testing/login", Csrf = "/_dotblaze/testing/csrf", User = "/_dotblaze/testing/user";

    public static string LoginUrl(IAuthenticatable user, string? guard) =>
        $"{Login}?type={Uri.EscapeDataString(user.GetType().AssemblyQualifiedName!)}&id={Uri.EscapeDataString(user.GetAuthIdentifier().ToString()!)}&guard={guard}";

    public static string Describe(IAuthenticatable user) => $"{user.GetType().FullName} {user.GetAuthIdentifier()}";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        // UseWhen, not Map: Map would change PathBase, and with it the path of the login cookie.
        app.UseWhen(c => c.Request.Path == Login, branch => branch.Run(context => ServiceScope.Use(context.RequestServices, async () =>
        {
            var type = Type.GetType(context.Request.Query["type"]!, throwOnError: true)!;
            var find = typeof(Model<>).MakeGenericType(type).GetMethod("Find", [typeof(object)])!;
            var task = (Task)find.Invoke(null, [context.Request.Query["id"].ToString()])!;
            await task;
            var user = task.GetType().GetProperty("Result")!.GetValue(task) as IAuthenticatable
                ?? throw new InvalidOperationException($"ActingAs: no {type.Name} with id {context.Request.Query["id"]}.");
            await (context.Request.Query["guard"].ToString() is { Length: > 0 } guard ? Auth.Guard(guard).Login(user) : Auth.Login(user));
        })));
        app.UseWhen(c => c.Request.Path == Csrf, branch =>
        {
            branch.UseAuthentication();   // the token is bound to the logged-in user
            branch.Run(context => context.Response.WriteAsync(
                context.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(context).RequestToken!));
        });
        app.UseWhen(c => c.Request.Path == User, branch =>
        {
            branch.UseAuthentication();
            branch.Run(context => ServiceScope.Use(context.RequestServices, async () =>
            {
                var user = context.Request.Query["guard"].ToString() is { Length: > 0 } guard ? Auth.Guard(guard).User<IAuthenticatable>() : Auth.User<IAuthenticatable>();
                await context.Response.WriteAsync(user is null ? "" : Describe(user));
            }));
        });
        next(app);
    };
}

/// <summary>A failed DotBlaze test assertion.</summary>
public sealed class AssertionFailedException(string message) : Exception(message);
