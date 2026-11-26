using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Http;

namespace DotBlaze.Tests;

/// <summary>Lets the request through when the "role" header is one of the parameters.</summary>
public sealed class EnsureRole : IParameterizedRouteMiddleware
{
    public static readonly List<string[]> Seen = [];

    public Task Handle(HttpContext context, Func<Task> next, string[] parameters)
    {
        Seen.Add(parameters);
        if (parameters.Contains(context.Request.Headers["role"].ToString())) return next();
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }
}

public sealed class AddTagHeader : IRouteMiddleware
{
    public async Task Handle(HttpContext context, Func<Task> next)
    {
        context.Response.Headers.Append("x-tag", "1");
        await next();
    }
}

[Collection("database")]
public class RouteMiddlewareTest
{
    static RouteRegistry Registry()
    {
        var registry = new RouteRegistry();
        registry.Aliases["role"] = typeof(EnsureRole);
        registry.Aliases["tag"] = typeof(AddTagHeader);
        return registry;
    }

    static async Task<(int Status, bool Reached)> Run(RouteMiddlewareEntry[] middleware, string role)
    {
        var http = new DefaultHttpContext { RequestServices = ServiceScope.Current };
        http.Request.Headers["role"] = role;
        http.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new RouteMiddlewareMetadata(middleware)), "test"));
        var reached = false;
        await RouteMiddlewarePipeline.Run(http, () => { reached = true; return Task.CompletedTask; });
        return (http.Response.StatusCode, reached);
    }

    [Fact]
    public void Parameters_after_the_colon_are_split_on_commas()
    {
        var entries = Registry().ResolveMiddleware(["tag", "role:admin, editor", "role"], "/x");

        Assert.Equal([typeof(AddTagHeader), typeof(EnsureRole), typeof(EnsureRole)], entries.Select(e => e.Type));
        Assert.Empty(entries[0].Parameters);
        Assert.Equal(["admin", "editor"], entries[1].Parameters);
        Assert.Empty(entries[2].Parameters);
    }

    [Fact]
    public void Unknown_aliases_and_parameters_for_plain_middleware_fail_at_startup()
    {
        var registry = Registry();
        var unknown = Assert.Throws<InvalidOperationException>(() => registry.ResolveMiddleware(["rol:admin"], "/x"));
        Assert.Contains("Unknown route middleware: rol", unknown.Message);

        var plain = Assert.Throws<InvalidOperationException>(() => registry.ResolveMiddleware(["tag:1"], "/x"));
        Assert.Contains("does not take parameters", plain.Message);
    }

    [Fact]
    public async Task Parameters_reach_the_middleware()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var middleware = Registry().ResolveMiddleware(["tag", "role:admin,editor"], "/x");

            var editor = await Run(middleware, "editor");
            Assert.True(editor.Reached);
            Assert.Equal(200, editor.Status);

            var guest = await Run(middleware, "guest");
            Assert.False(guest.Reached);
            Assert.Equal(403, guest.Status);

            Assert.Equal(["admin", "editor"], EnsureRole.Seen[^1]);

            // Without parameters the middleware gets an empty array; also callable as a plain IRouteMiddleware.
            var none = Registry().ResolveMiddleware(["role"], "/x");
            Assert.False((await Run(none, "admin")).Reached);
            Assert.Empty(EnsureRole.Seen[^1]);
        });
    }
}

/// <summary>Redirects like "auth" does for a guest.</summary>
public sealed class RedirectAway : IRouteMiddleware
{
    public Task Handle(HttpContext context, Func<Task> next)
    {
        context.Response.Redirect("/login");
        return Task.CompletedTask;
    }
}

public sealed class NullViews : IViewRenderer
{
    public Task<string> Render(string view, object? model = null) => Task.FromResult("");
}

/// <summary>Live components run the page route's middleware and Can checks again on every update.</summary>
[Collection("database")]
public class LivePersistentMiddlewareTest
{
    static (LiveManager Live, HttpContext Http) Setup(params RouteMiddlewareEntry[] middleware)
    {
        var services = ServiceScope.Current;
        var http = new DefaultHttpContext { RequestServices = services };
        http.Request.Method = "GET";
        http.Request.Path = "/reports/7";
        http.Request.QueryString = new QueryString("?tab=2");
        http.Request.RouteValues["report"] = "7";
        http.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new RouteMiddlewareMetadata(middleware)), "page"));
        var accessor = new HttpContextAccessor { HttpContext = http };
        var live = ActivatorUtilities.CreateInstance<LiveManager>(services, accessor, new NullViews());
        return (live, http);
    }

    static RouteMiddlewareEntry[] Resolve(params string[] names)
    {
        var routes = ServiceScope.Current.GetRequiredService<RouteRegistry>();
        routes.Aliases["role"] = typeof(EnsureRole);
        routes.Aliases["away"] = typeof(RedirectAway);
        return routes.ResolveMiddleware(names, "/reports/7");
    }

    // The live update request that follows the page.
    static void BecomeUpdate(HttpContext http, string role)
    {
        http.Request.Method = "POST";
        http.Request.Path = "/_live/update";
        http.Request.QueryString = QueryString.Empty;
        http.Request.Headers.Accept = "application/json";
        http.Request.Headers["role"] = role;
        http.Request.RouteValues.Clear();
        http.Response.Body = new MemoryStream();
    }

    static async Task<(int Status, string Body)> Execute(IResult result, HttpContext http)
    {
        http.Response.Body = new MemoryStream();
        await result.ExecuteAsync(http);
        http.Response.Body.Position = 0;
        return (http.Response.StatusCode, await new StreamReader(http.Response.Body).ReadToEndAsync());
    }

    [Fact]
    public async Task Stores_persistent_middleware_with_parameters_and_skips_guest_and_signed()
    {
        var app = await TestApp.Create();
        await app.Run(() =>
        {
            var (live, _) = Setup(Resolve("auth", "role:admin,editor", "guest", "signed"));
            var info = live.RouteInfo()!;
            Assert.Equal(["auth", "role:admin,editor"], info["middleware"].Deserialize<string[]>()!);
            Assert.Equal("/reports/7", (string?)info["path"]);
            Assert.Equal("?tab=2", (string?)info["query"]);
            Assert.Equal("7", (string?)info["values"]!["report"]);

            var (plain, _) = Setup(Resolve("guest"));
            Assert.Null(plain.RouteInfo());   // nothing to check again
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Runs_the_middleware_again_as_the_page_request()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var (live, http) = Setup(Resolve("role:admin,editor"));
            var info = live.RouteInfo()!;
            EnsureRole.Seen.Clear();

            BecomeUpdate(http, "editor");
            Assert.Null(await live.CheckRoute(info));                    // still allowed
            Assert.Equal(["admin", "editor"], EnsureRole.Seen[^1]);
            Assert.Equal("POST", http.Request.Method);                   // the update request is restored
            Assert.Equal("/_live/update", http.Request.Path.Value);
            Assert.Equal("application/json", http.Request.Headers.Accept.ToString());

            BecomeUpdate(http, "viewer");                                // the role was taken away
            var refused = await live.CheckRoute(info);
            Assert.NotNull(refused);
            Assert.Equal(403, (await Execute(refused, http)).Status);
        });
    }

    [Fact]
    public async Task A_redirecting_middleware_becomes_a_redirect_effect()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var (live, http) = Setup(Resolve("away"));
            var info = live.RouteInfo()!;
            BecomeUpdate(http, "");
            var (status, body) = await Execute((await live.CheckRoute(info))!, http);
            Assert.Equal(200, status);
            Assert.Equal("""{"effects":{"redirect":"/login"}}""", body);
            Assert.False(http.Response.Headers.ContainsKey("Location"));
        });
    }

    [Fact]
    public async Task Can_checks_run_again_with_models_fetched_again()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var author = new Author { Name = "Ali", Password = "secret" };
            await author.Save();
            var book = new Book { AuthorId = author.Id, Title = "Persistent" };
            await book.Save();

            var (live, http) = Setup();
            http.Items[PassedCan.ItemsKey] = new List<PassedCan> { new("view-any", [typeof(Book)]) };
            var info = live.RouteInfo()!;
            BecomeUpdate(http, "");
            Assert.Null(await live.CheckRoute(info));                    // guests may view any book

            var (denied, deniedHttp) = Setup();
            deniedHttp.Items[PassedCan.ItemsKey] = new List<PassedCan> { new("update", [book]) };
            var stored = denied.RouteInfo()!;
            Assert.Equal(book.Id, (long)stored["can"]![0]!["args"]![0]!["value"]!["id"]!);   // the model by its key, fetched again
            BecomeUpdate(deniedHttp, "");
            var refused = await denied.CheckRoute(stored);                // a guest may not update it
            Assert.Equal(403, (await Execute(refused!, deniedHttp)).Status);
        });
    }
}
