using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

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
    // The page /reports/{report}, the only route; the router matches it again on updates.
    static (LiveManager Live, HttpContext Http) Setup(params RouteMiddlewareEntry[] middleware)
    {
        var services = ServiceScope.Current;
        var page = new RouteEndpoint(_ => Task.CompletedTask, Microsoft.AspNetCore.Routing.Patterns.RoutePatternFactory.Parse("reports/{report}"), 0,
            new EndpointMetadataCollection(new RouteMiddlewareMetadata(middleware), new HttpMethodMetadata(["GET"]), new RouteNameIs("reports.show")), "page");
        var routing = new ServiceCollection().AddRouting().BuildServiceProvider();
        var matcher = new LiveRouteMatcher(new DefaultEndpointDataSource(page), routing.GetRequiredService<ParameterPolicyFactory>());
        var http = new DefaultHttpContext { RequestServices = services };
        http.Request.Method = "GET";
        http.Request.Path = "/reports/7";
        http.Request.QueryString = new QueryString("?tab=2");
        http.Request.RouteValues["report"] = "7";
        http.SetEndpoint(page);
        var accessor = new HttpContextAccessor { HttpContext = http };
        var live = ActivatorUtilities.CreateInstance<LiveManager>(services, accessor, new NullViews(), matcher);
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
    public async Task Stores_the_page_and_runs_its_route_middleware_except_guest_and_signed()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var (live, http) = Setup(Resolve("role:admin,editor", "guest", "signed"));
            var info = live.RouteInfo()!;
            Assert.Equal("/reports/7", (string?)info["path"]);
            Assert.Equal("GET", (string?)info["method"]);
            Assert.Equal("?tab=2", (string?)info["query"]);
            Assert.Equal("reports.show|/reports/{report}", (string?)info["route"]);
            Assert.Null(info["middleware"]);   // read from the route on every update

            // "signed" would refuse (no signature) and "guest" redirect a signed-in user: neither runs again.
            EnsureRole.Seen.Clear();
            BecomeUpdate(http, "admin");
            Assert.Null(await live.CheckRoute(info));
            Assert.Equal(["admin", "editor"], Assert.Single(EnsureRole.Seen));

            var (plain, _) = Setup(Resolve("guest"));
            Assert.NotNull(plain.RouteInfo());   // the route is matched again even without middleware to run
        });
    }

    [Fact]
    public async Task A_page_whose_path_now_resolves_elsewhere_is_refused_as_expired()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var (live, http) = Setup();
            var info = live.RouteInfo()!;
            info["path"] = "/elsewhere";
            BecomeUpdate(http, "");
            var (status, body) = await Execute((await live.CheckRoute(info))!, http);
            Assert.Equal(404, status);
            Assert.Contains("\"expired\":true", body);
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

[Collection("database")]
public class BuiltInMiddlewareTest
{
    static RouteRegistry Registry()
    {
        var registry = new RouteRegistry();
        registry.Aliases["tag"] = typeof(AddTagHeader);
        return registry;
    }

    static string[] Names(RouteMiddlewareEntry[] entries) => [.. entries.Select(e => e.Name)];

    [Fact]
    public void Groups_expand_and_routes_are_in_web_unless_they_say_otherwise()
    {
        var registry = Registry();
        RouteDefinition Route(params string[] middleware) => new()
        {
            Methods = ["GET"], Pattern = "/x", Controller = typeof(object), Action = typeof(object).GetMethod("ToString")!, NamePrefix = "",
            MiddlewareNames = [.. middleware],
        };

        Assert.Equal(["trim-strings", "csrf", "auth"], Names(registry.ResolveMiddleware(Route("auth").EffectiveMiddlewareNames, "/x")));
        Assert.Equal(["trim-strings", "csrf.api", "throttle:api", "auth"], Names(registry.ResolveMiddleware(Route("api", "auth").EffectiveMiddlewareNames, "/x")));
        Assert.Equal(["trim-strings", "auth"], Names(registry.ResolveMiddleware(Route("auth").EffectiveMiddlewareNames, "/x", ["csrf"])));

        registry.MiddlewareGroups["admin"] = ["web", "auth", "tag"];
        registry.MiddlewareGroups["web"].Add("tag");
        Assert.Equal(["trim-strings", "csrf", "tag", "auth"], Names(registry.ResolveMiddleware(["web", "admin"], "/x")));   // repeats run once

        registry.MiddlewareGroups["loop"] = ["loop"];
        Assert.Contains("contains itself", Assert.Throws<InvalidOperationException>(() => registry.ResolveMiddleware(["loop"], "/x")).Message);
    }

    [Fact]
    public async Task Trim_strings_trims_query_form_and_json_but_not_passwords()
    {
        var http = new DefaultHttpContext();
        http.Request.QueryString = new QueryString("?q=%20hi%20&Password=%20p%20");
        http.Request.ContentType = "application/x-www-form-urlencoded";
        http.Request.Body = new MemoryStream("Name=+Ali+&PasswordConfirmation=+p+&user%5Bcurrent_password%5D=+c+"u8.ToArray());
        await new TrimStrings().Handle(http, () => Task.CompletedTask);
        Assert.Equal("hi", http.Request.Query["q"]);
        Assert.Equal(" p ", http.Request.Query["Password"]);
        Assert.Equal("Ali", http.Request.Form["Name"]);
        Assert.Equal(" p ", http.Request.Form["PasswordConfirmation"]);
        Assert.Equal(" c ", http.Request.Form["user[current_password]"]);

        TrimStrings.Except("Signature");
        var json = new DefaultHttpContext();
        json.Request.ContentType = "application/json";
        json.Request.Body = new MemoryStream("""{"title":"  Hi ","tags":[" a ",1],"author":{"name":" B ","password":" x "},"signature":" s "}"""u8.ToArray());
        await new TrimStrings().Handle(json, () => Task.CompletedTask);
        var body = await new StreamReader(json.Request.Body).ReadToEndAsync();
        Assert.Equal("""{"title":"Hi","tags":["a",1],"author":{"name":"B","password":" x "},"signature":" s "}""", body);
        Assert.Equal(body.Length, json.Request.ContentLength);
    }

    [Fact]
    public async Task Throttle_counts_per_user_or_ip_and_uses_named_limiters()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            Cache.Fake();
            async Task<int> Request(string[] parameters, string ip = "10.0.0.1")
            {
                var http = new DefaultHttpContext { RequestServices = ServiceScope.Current };
                http.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(ip);
                http.Response.Body = new MemoryStream();
                await new ThrottleRequests().Handle(http, () => Task.CompletedTask, parameters);
                return http.Response.StatusCode;
            }

            Assert.Equal(200, await Request(["2", "1"]));
            Assert.Equal(200, await Request(["2", "1"]));
            Assert.Equal(429, await Request(["2", "1"]));
            Assert.Equal(200, await Request(["2", "1"], "10.0.0.2"));          // another IP address
            Assert.Equal(200, await Request(["2", "1", "uploads"]));           // a prefix counts separately

            RateLimiter.For("search", _ => Limit.PerMinute(1).By("everyone"));
            Assert.Equal(200, await Request(["search"]));
            Assert.Equal(429, await Request(["search"], "10.0.0.9"));          // shared key
            RateLimiter.For("open", _ => Limit.None());
            for (var i = 0; i < 5; i++) Assert.Equal(200, await Request(["open"]));
            RateLimiter.For("custom", _ => Limit.PerMinute(0).WithResponse(c => c.Response.WriteAsync("slow down")));
            Assert.Equal(429, await Request(["custom"]));

            await Assert.ThrowsAsync<InvalidOperationException>(() => Request(["missing"]));
        });
    }

    sealed class RejectingAntiforgery : Microsoft.AspNetCore.Antiforgery.IAntiforgery
    {
        public Microsoft.AspNetCore.Antiforgery.AntiforgeryTokenSet GetAndStoreTokens(HttpContext c) => throw new NotSupportedException();
        public Microsoft.AspNetCore.Antiforgery.AntiforgeryTokenSet GetTokens(HttpContext c) => throw new NotSupportedException();
        public Task<bool> IsRequestValidAsync(HttpContext c) => Task.FromResult(false);
        public Task ValidateRequestAsync(HttpContext c) => throw new NotSupportedException();
        public void SetCookieTokenAndHeader(HttpContext c) { }
    }

    [Fact]
    public async Task Csrf_checks_unsafe_methods_unless_ignored()
    {
        async Task<(int Status, bool Reached)> Request(string method, params object[] metadata)
        {
            var http = new DefaultHttpContext();
            http.Request.Method = method;
            http.Response.Body = new MemoryStream();
            http.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(metadata), "x"));
            var reached = false;
            await new ValidateCsrfToken(new RejectingAntiforgery()).Handle(http, () => { reached = true; return Task.CompletedTask; });
            return (http.Response.StatusCode, reached);
        }

        Assert.True((await Request("GET")).Reached);
        Assert.Equal((419, false), await Request("POST"));
        Assert.Equal((419, false), await Request("DELETE"));
        Assert.True((await Request("POST", new Microsoft.AspNetCore.Mvc.IgnoreAntiforgeryTokenAttribute())).Reached);
    }
}
