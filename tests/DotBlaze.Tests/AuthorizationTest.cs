using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

/// <summary>Discovered automatically: a Policy&lt;Book&gt; in the application assembly.</summary>
public class BookPolicy(IConfiguration config) : Policy<Book>
{
    public bool? Before(Member user, string ability) => user.IsAdmin ? true : null;

    public bool ViewAny(Member? user) => true;                               // guests allowed (nullable user)
    public bool Create(Member user) => config["books:open"] == "yes";
    public Task<bool> Update(Member user, Book book) => Task.FromResult(book.AuthorId == user.Id);
    public bool Delete(Member user, Book book) => false;
}

[Collection("database")]
public class GateTest
{
    static Member User(long id, bool admin = false) => new() { Id = id, Name = $"u{id}", IsAdmin = admin };

    [Fact]
    public async Task Abilities_and_before_callbacks()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            Gate.Define<Member>("see-dashboard", u => u.Name.StartsWith('u'));
            Gate.Define<Member, string>("change-setting", async (u, setting) => { await Task.Yield(); return setting == "theme"; });
            Gate.Define<Member, Book>("publish", (u, b) => true);

            Assert.True(await Gate.ForUser(User(1)).Allows("see-dashboard"));
            Assert.False(await Gate.ForUser(null).Allows("see-dashboard"));          // guests are denied
            Assert.False(await Gate.Allows("see-dashboard"));                       // no request: guest
            Assert.False(await Gate.ForUser(User(1)).Allows("unknown-ability"));
            Assert.True(await Gate.ForUser(User(1)).Allows("change-setting", "theme"));
            Assert.False(await Gate.ForUser(User(1)).Allows("change-setting", "email"));
            Assert.False(await Gate.ForUser(User(7)).Allows("publish", new Book { AuthorId = 7 }));   // Book has a policy: it decides (no Publish method)
            await Assert.ThrowsAsync<AuthorizationException>(() => Gate.ForUser(User(1)).Authorize("unknown-ability"));

            Gate.Before((user, ability) => ability == "unknown-ability" ? true : null);
            Assert.True(await Gate.ForUser(null).Allows("unknown-ability"));
        });
    }

    [Fact]
    public async Task Policies_are_discovered_and_called_with_the_model()
    {
        var app = await TestApp.Create(new() { ["books:open"] = "yes" });
        await app.Run(async () =>
        {
            var own = new Book { AuthorId = 1 };
            var other = new Book { AuthorId = 2 };
            var gate = Gate.ForUser(User(1));

            Assert.True(await gate.Allows("update", own));
            Assert.False(await gate.Allows("update", other));
            Assert.True(await gate.Denies("delete", own));
            Assert.True(await gate.Allows("create", typeof(Book)));                 // a model type for abilities without an instance
            Assert.True(await Gate.ForUser(null).Allows("view-any", typeof(Book)));
            Assert.False(await Gate.ForUser(null).Allows("update", own));            // non-nullable user: guests denied

            var admin = Gate.ForUser(User(9, admin: true));
            Assert.True(await admin.Allows("delete", other));                       // Before() decides
            await Assert.ThrowsAsync<AuthorizationException>(() => gate.Authorize("update", other));
        });
    }
}

[Collection("database")]
public class RouteCanTest
{
    // Runs the filter behind Route...Can(...) for a guest, with the given action arguments.
    static async Task<(bool Ran, IActionResult? Result)> Run(CanMetadata can, Dictionary<string, object?> arguments)
    {
        var http = new DefaultHttpContext { RequestServices = ServiceScope.Current };
        http.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(can), "test"));
        var context = new ActionExecutingContext(new ActionContext(http, new RouteData(), new ActionDescriptor()), [], arguments, controller: new object());
        var ran = false;
        await new GateFilter().OnActionExecutionAsync(context, () => { ran = true; return Task.FromResult<ActionExecutedContext>(null!); });
        return (ran, context.Result);
    }

    [Fact]
    public async Task Can_metadata_authorizes_with_bound_action_arguments()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var allowed = await Run(new CanMetadata("view-any", [], typeof(Book)), []);
            Assert.True(allowed.Ran);

            var denied = await Run(new CanMetadata("update", ["book"], null), new() { ["Book"] = new Book { AuthorId = 1 } });
            Assert.False(denied.Ran);
            Assert.Equal(403, Assert.IsType<ContentResult>(denied.Result).StatusCode);

            await Assert.ThrowsAsync<InvalidOperationException>(() => Run(new CanMetadata("update", ["post"], null), []));
        });
    }
}

[Collection("database")]
public class RateLimiterTest
{
    [Fact]
    public async Task Counts_hits_within_the_window_and_clears()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            const string key = "login:ali@example.test|127.0.0.1";
            Assert.False(await RateLimiter.TooManyAttempts(key, 2));
            Assert.Equal(1, await RateLimiter.Hit(key, decaySeconds: 30));
            Assert.Equal(2, await RateLimiter.Hit(key, decaySeconds: 30));
            Assert.True(await RateLimiter.TooManyAttempts(key, 2));
            Assert.Equal(0, await RateLimiter.RemainingAttempts(key, 2));
            Assert.InRange(await RateLimiter.AvailableIn(key), 29, 30);

            await RateLimiter.Clear(key);
            Assert.Equal(0, await RateLimiter.Attempts(key));

            var runs = 0;
            Assert.True(await RateLimiter.Attempt("send", 1, () => { runs++; return Task.CompletedTask; }));
            Assert.False(await RateLimiter.Attempt("send", 1, () => { runs++; return Task.CompletedTask; }));
            Assert.Equal(1, runs);

            await RateLimiter.Hit("short", decaySeconds: 1);
            await Task.Delay(1100);
            Assert.Equal(0, await RateLimiter.Attempts("short"));                  // window expired
        });
    }
}

[Collection("database")]
public class UrlTest
{
    public class LinkController : Microsoft.AspNetCore.Mvc.ControllerBase
    {
        public void Show() { }
        public void Files() { }
    }

    static HttpRequest RequestFor(string url)
    {
        var uri = new Uri(url);
        var context = new DefaultHttpContext();
        context.Request.Path = Uri.UnescapeDataString(uri.AbsolutePath);
        context.Request.QueryString = new QueryString(uri.Query);
        return context.Request;
    }

    [Fact]
    public async Task Named_routes_fill_parameters_and_use_app_url_outside_requests()
    {
        var app = await TestApp.Create();
        await app.Run(() =>
        {
            Route.Get<LinkController>("/users/{user}/posts/{post:int}", c => c.Show).Name("posts.show");
            Route.Get<LinkController>("/files/{folder?}", c => c.Files).Name("files");

            Assert.Equal("https://example.test/users/a%20b/posts/5?tab=comments&page=2",
                URL.Route("posts.show", new { user = "a b", post = 5, tab = "comments", page = 2 }));
            Assert.Equal("/files", URL.Route("files", absolute: false));
            Assert.Equal("/files/docs", URL.Route("files", new { folder = "docs" }, absolute: false));
            Assert.Equal("https://example.test/about", URL.To("/about"));
            Assert.Contains("missing the 'post' parameter", Assert.Throws<InvalidOperationException>(() => URL.Route("posts.show", new { user = 1 })).Message);
            Assert.Throws<InvalidOperationException>(() => URL.Route("nope"));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Forced_scheme_applies_to_generated_urls_and_can_be_reset()
    {
        var app = await TestApp.Create(new() { ["app:url"] = "http://example.test:8080/base" });
        await app.Run(() =>
        {
            Route.Get<LinkController>("/files/{folder?}", c => c.Files).Name("files");
            Assert.Equal("http://example.test:8080/base/about", URL.To("/about"));
            URL.ForceScheme("https");
            Assert.Equal("https://example.test:8080/base/about", URL.To("/about"));
            Assert.Equal("https://example.test:8080/base/files/docs", URL.Route("files", new { folder = "docs" }));
            Assert.Equal("/files/docs", URL.Route("files", new { folder = "docs" }, absolute: false));
            Assert.Equal("http://other.test/path?q=1", URL.To("http://other.test/path?q=1"));
            URL.ForceScheme(null);
            Assert.Equal("http://example.test:8080/base/about", URL.To("/about"));

            var accessor = ServiceScope.Current.GetRequiredService<IHttpContextAccessor>();
            accessor.HttpContext = new DefaultHttpContext();
            var request = accessor.HttpContext.Request;
            request.Scheme = "http";
            request.Host = new HostString("request.test:8080");
            request.PathBase = "/mounted";
            try
            {
                URL.ForceScheme("https");
                Assert.Equal("https://request.test:8080/mounted/about", URL.To("/about"));
                Assert.Equal("https://request.test:8080/mounted/files", URL.Route("files"));
                Assert.Equal("http", request.Scheme);
                request.PathBase = "";
                var signed = URL.TemporarySignedRoute("files", TimeSpan.FromMinutes(5));
                Assert.StartsWith("https://request.test:8080/files?", signed);
                Assert.True(URL.HasValidSignature(RequestFor(signed)));
                Assert.StartsWith("/files?", URL.SignedRoute("files", absolute: false));
                URL.ForceScheme("");
                Assert.Equal("http://request.test:8080/about", URL.To("/about"));
                request.Scheme = "https";
                URL.ForceScheme("http");
                Assert.Equal("http://request.test:8080/about", URL.To("/about"));
                URL.ForceScheme(null);
                Assert.Equal("https://request.test:8080/about", URL.To("/about"));
                Assert.Throws<ArgumentException>(() => URL.ForceScheme("https://"));
            }
            finally { accessor.HttpContext = null; }
            return Task.CompletedTask;
        });
        var other = await TestApp.Create();
        await app.Run(() => { URL.ForceScheme("http"); return Task.CompletedTask; });
        await other.Run(() => { Assert.Equal("https://example.test/about", URL.To("/about")); return Task.CompletedTask; });
    }

    [Fact]
    public async Task Signed_urls_reject_tampering_and_expire()
    {
        var app = await TestApp.Create();
        await app.Run(() =>
        {
            Route.Get<LinkController>("/users/{user}/posts/{post}", c => c.Show).Name("posts.show");

            var url = URL.SignedRoute("posts.show", new { user = "jo@example.test", post = 5 });
            Assert.StartsWith("https://example.test/users/jo%40example.test/posts/5?signature=", url);
            Assert.True(URL.HasValidSignature(RequestFor(url)));
            Assert.False(URL.HasValidSignature(RequestFor(url.Replace("/posts/5", "/posts/6"))));
            Assert.False(URL.HasValidSignature(RequestFor(url + "&admin=1")));
            Assert.False(URL.HasValidSignature(RequestFor("https://example.test/users/jo/posts/5")));

            var temporary = URL.TemporarySignedRoute("posts.show", TimeSpan.FromMinutes(5), new { user = 1, post = 2 });
            Assert.Contains("expires=", temporary);
            Assert.True(URL.HasValidSignature(RequestFor(temporary)));

            var expired = URL.TemporarySignedRoute("posts.show", TimeSpan.FromMinutes(-1), new { user = 1, post = 2 });
            Assert.False(URL.HasValidSignature(RequestFor(expired)));
            return Task.CompletedTask;
        });
    }
}
