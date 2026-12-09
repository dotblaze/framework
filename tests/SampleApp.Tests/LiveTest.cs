using DotBlaze;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SampleApp.Tests;

/// <summary>Drives a live component over HTTP the way live.js does: snapshot + checksum + updates + calls.</summary>
public sealed class LiveDriver
{
    readonly HttpClient browser;
    readonly string token;

    public string Snapshot { get; private set; }
    public string Checksum { get; private set; }
    public string Html { get; private set; } = "";
    public JsonElement Effects { get; private set; }
    public JsonNode Data => JsonNode.Parse(Snapshot)!["data"]!;
    public JsonNode Memo => JsonNode.Parse(Snapshot)!["memo"]!;

    LiveDriver(HttpClient browser, string token, string snapshot, string checksum)
    {
        this.browser = browser;
        this.token = token;
        Snapshot = snapshot;
        Checksum = checksum;
    }

    /// <summary>Every live component on the page, in order.</summary>
    public static async Task<List<LiveDriver>> On(HttpClient browser, string page)
    {
        var html = await browser.GetStringAsync(page);
        var token = WebUtility.HtmlDecode(Regex.Match(html, "<meta name=\"live-token\" content=\"([^\"]+)\"").Groups[1].Value);
        Assert.False(string.IsNullOrEmpty(token), "No @Live.Scripts() on " + page);
        return Regex.Matches(html, "live:snapshot=\"([^\"]*)\" live:checksum=\"([^\"]*)\"")
            .Select(m => new LiveDriver(browser, token, WebUtility.HtmlDecode(m.Groups[1].Value), WebUtility.HtmlDecode(m.Groups[2].Value)))
            .ToList();
    }

    public static async Task<LiveDriver> Find(HttpClient browser, string page, string name) =>
        (await On(browser, page)).FirstOrDefault(c => (string?)c.Memo["name"] == name) ?? throw new Xunit.Sdk.XunitException($"No '{name}' component on {page}.");

    public Task<HttpResponseMessage> Call(string method, params object?[] args) => Send(null, (method, args));

    public Task<HttpResponseMessage> Set(object updates, params (string Method, object?[] Args)[] calls) => Send(updates, calls);

    public async Task<HttpResponseMessage> Send(object? updates, params (string Method, object?[] Args)[] calls)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/_live/update")
        {
            Content = JsonContent.Create(new
            {
                snapshot = Snapshot,
                checksum = Checksum,
                updates = updates ?? new { },
                calls = calls.Select(c => new { method = c.Method, @params = c.Args }),
            }),
        };
        request.Headers.Add("RequestVerificationToken", token);
        var response = await browser.SendAsync(request);
        if (response.IsSuccessStatusCode)
        {
            var json = await response.Content.ReadFromJsonAsync<JsonElement>();
            Effects = json.GetProperty("effects");
            if (!json.TryGetProperty("snapshot", out var snapshot)) return response;   // the page's middleware redirected
            Snapshot = snapshot.GetString()!;
            Checksum = json.GetProperty("checksum").GetString()!;
            Html = json.GetProperty("html").GetString() ?? Html;
        }
        return response;
    }

    public async Task<string> Upload(string name, byte[] content, string contentType)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new(contentType);
        form.Add(file, "files", name);
        form.Add(new StringContent(Snapshot), "snapshot");
        form.Add(new StringContent(Checksum), "checksum");
        var request = new HttpRequestMessage(HttpMethod.Post, "/_live/upload") { Content = form };
        request.Headers.Add("RequestVerificationToken", token);
        var response = await browser.SendAsync(request);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return response.IsSuccessStatusCode ? json.GetProperty("tokens")[0].GetString()! : "error:" + (int)response.StatusCode;
    }

    /// <summary>A copy whose snapshot is changed by <paramref name="edit"/> and signed with the app's keys, as the server would.</summary>
    public LiveDriver Resigned(IServiceProvider services, Action<JsonNode> edit)
    {
        var root = JsonNode.Parse(Snapshot)!;
        edit(root);
        var snapshot = root.ToJsonString();
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(snapshot)));
        var provider = (Microsoft.AspNetCore.DataProtection.IDataProtectionProvider)services.GetService(typeof(Microsoft.AspNetCore.DataProtection.IDataProtectionProvider))!;
        var signer = provider.CreateProtector("DotBlaze.Live.Snapshot");
        return new LiveDriver(browser, token, snapshot, Microsoft.AspNetCore.DataProtection.DataProtectionCommonExtensions.Protect(signer, digest));
    }

    public LiveDriver Tampered()
    {
        var copy = new LiveDriver(browser, token, Snapshot.Replace("\"Count\":", "\"Count\":10"), Checksum);
        return copy;
    }
}

[Collection("app")]
public class LiveComponentTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Batches_keep_component_results_isolated_and_still_require_csrf()
    {
        var browser = app.Browser();
        var components = await LiveDriver.On(browser, "/");
        var counter = components.First(c => (string?)c.Memo["name"] == "counter");
        var html = await browser.GetStringAsync("/");
        var token = WebUtility.HtmlDecode(Regex.Match(html, "<meta name=\"live-token\" content=\"([^\"]+)\"").Groups[1].Value);
        var body = new
        {
            components = new object[]
            {
                new { snapshot = counter.Snapshot, checksum = counter.Checksum, calls = new[] { new { method = "Increment" } } },
                new { snapshot = counter.Snapshot, checksum = counter.Checksum, updates = new { Step = 999 } },
                new { snapshot = counter.Snapshot, checksum = "forged", calls = new[] { new { method = "Increment" } } },
            },
        };
        Assert.Equal((HttpStatusCode)419, (await browser.PostAsJsonAsync("/_live/batch", body)).StatusCode);
        var request = new HttpRequestMessage(HttpMethod.Post, "/_live/batch") { Content = JsonContent.Create(body) };
        request.Headers.Add("RequestVerificationToken", token);
        var response = await browser.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var results = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("components");
        Assert.Equal(new[] { 200, 403, 403 }, results.EnumerateArray().Select(r => r.GetProperty("status").GetInt32()));
        var saved = JsonDocument.Parse(results[0].GetProperty("body").GetString()!).RootElement;
        Assert.Equal(1, (int)JsonNode.Parse(saved.GetProperty("snapshot").GetString()!)!["data"]!["Count"]!);
    }

    [Fact]
    public async Task Temporary_previews_verify_tokens_and_image_bytes()
    {
        var browser = await app.SignUp("preview@example.com");
        var form = await LiveDriver.Find(browser, "/posts/create", "post-form");
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
        var token = await form.Upload("preview.png", png, "text/html");
        var response = await browser.GetAsync("/_live/preview?token=" + Uri.EscapeDataString(token));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(png, await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/_live/preview?token=forged")).StatusCode);
        var svg = await form.Upload("unsafe.png", "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"u8.ToArray(), "image/png");
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/_live/preview?token=" + Uri.EscapeDataString(svg))).StatusCode);
    }

    [Fact]
    public async Task Counter_increments_and_keeps_state_between_requests()
    {
        var page = await LiveDriver.On(app.Browser(), "/");
        var group = page.Single(c => (string?)c.Memo["name"] == "counter-group");
        var counter = page.Single(c => (string?)c.Memo["name"] == "counter");

        Assert.Equal(HttpStatusCode.OK, (await counter.Call("Increment")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await counter.Call("Increment")).StatusCode);
        Assert.Contains("data-count>2</span>", counter.Html);
        Assert.Equal(2, (int)counter.Data["Count"]!);
        Assert.Contains($"live:id=\"{counter.Memo["id"]}\"", counter.Html);

        // The parent re-renders: the existing child stays a placeholder (the browser keeps it), a new one is rendered in full.
        await group.Set(new { Title = "My counters" }, ("Add", []));
        Assert.Contains("data-title>My counters</h2>", group.Html);
        Assert.Contains($"<div live:id=\"{counter.Memo["id"]}\"></div>", group.Html);
        Assert.Contains("step 2", group.Html);
        Assert.Single(Regex.Matches(group.Html, "live:snapshot="));
    }

    [Fact]
    public async Task Rejects_tampering_locked_properties_unknown_actions_and_missing_csrf()
    {
        var counter = (await LiveDriver.On(app.Browser(), "/")).First(c => (string?)c.Memo["name"] == "counter");

        Assert.Equal(HttpStatusCode.Forbidden, (await counter.Tampered().Call("Increment")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await counter.Set(new { Step = 100 })).StatusCode);   // [Locked]
        Assert.Equal(HttpStatusCode.NotFound, (await counter.Call("Nope")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await counter.Call("Mount")).StatusCode);               // lifecycle hooks are not actions
        Assert.Equal(HttpStatusCode.NotFound, (await counter.Call("Redirect", "https://evil.example")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await counter.Call("ToString")).StatusCode);

        var noToken = await app.Browser().PostAsJsonAsync("/_live/update", new { snapshot = counter.Snapshot, checksum = counter.Checksum });
        Assert.Equal((HttpStatusCode)419, noToken.StatusCode);
    }

    [Fact]
    public async Task Updates_run_the_page_routes_middleware_again()
    {
        var author = await app.SignUp("live-persistent@example.com");
        var form = await LiveDriver.Find(author, "/posts/create", "post-form");
        Assert.Equal("posts.create|/posts/create", (string?)form.Memo["route"]!["route"]);
        Assert.Equal("/posts/create", (string?)form.Memo["route"]!["path"]);
        Assert.Null(form.Memo["route"]!["middleware"]);   // taken from the route on every update, not from the snapshot

        await form.Set(new { Title = "Still verified" });
        Assert.Contains("Still verified", form.Html);

        // The email address is no longer verified: "verified" sends the browser to the notice, like a page load would.
        await ServiceScope.Run(app.Services, () => DB.Table("users").Where("email", "live-persistent@example.com").Update(new { email_verified_at = (DateTime?)null }));
        var before = form.Snapshot;
        var refused = await form.Set(new { Title = "Not any more" });
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        Assert.Equal("/verify-email", form.Effects.GetProperty("redirect").GetString());
        Assert.Equal(before, form.Snapshot);   // no new state

        // Uploads run the same checks: they need the component's snapshot, and the page's middleware.
        var token = WebUtility.HtmlDecode(Regex.Match(await author.GetStringAsync("/"), "<meta name=\"live-token\" content=\"([^\"]+)\"").Groups[1].Value);
        async Task<HttpResponseMessage> Upload(bool withSnapshot)
        {
            var body = new MultipartFormDataContent { { new ByteArrayContent([1, 2, 3]), "files", "a.png" } };
            if (withSnapshot) { body.Add(new StringContent(form.Snapshot), "snapshot"); body.Add(new StringContent(form.Checksum), "checksum"); }
            var request = new HttpRequestMessage(HttpMethod.Post, "/_live/upload") { Content = body };
            request.Headers.Add("RequestVerificationToken", token);
            return await author.SendAsync(request);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(withSnapshot: false)).StatusCode);
        var refusedUpload = await Upload(withSnapshot: true);
        Assert.Equal(HttpStatusCode.OK, refusedUpload.StatusCode);
        Assert.Contains("\"redirect\":\"/verify-email\"", await refusedUpload.Content.ReadAsStringAsync());

        // A page without middleware of its own still records its route, so it is matched again on updates.
        var counter = await LiveDriver.Find(author, "/", "counter-group");
        Assert.Equal("home|/", (string?)counter.Memo["route"]!["route"]);

        // After logging out, the CSRF token (bound to the user) is refused before anything else.
        var guestCounter = await LiveDriver.Find(app.Browser(), "/", "counter-group");
        await author.Submit("/", "/logout", []);
        Assert.Equal((HttpStatusCode)419, (await form.Call("$refresh")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await guestCounter.Call("$refresh")).StatusCode);
    }

    [Fact]
    public async Task Lazy_component_renders_its_placeholder_then_loads()
    {
        var author = await app.SignUp("lazy@example.com");
        await author.Submit("/posts/create", "/posts", new() { ["Title"] = "Lazy", ["Body"] = "x" });

        var html = await app.Browser().GetStringAsync("/");
        Assert.Contains("Loading stats&hellip;</p>", html);
        Assert.Contains("live:lazy", html);

        var stats = await LiveDriver.Find(app.Browser(), "/", "post-stats");
        await stats.Call("__lazyLoad");
        Assert.Matches(@"\d+ posts by \d+ authors\.", stats.Html);
        Assert.False((bool)stats.Memo["lazy"]!);
    }

    [Fact]
    public async Task Post_form_validates_live_uploads_a_cover_and_redirects_with_flash()
    {
        var author = await app.SignUp("live-form@example.com");
        var form = await LiveDriver.Find(author, "/posts/create", "post-form");

        // Real-time validation of one field (Updated hook) leaves the others alone.
        await form.Set(new { Title = "" });
        Assert.Contains("must not be empty", form.Html);
        Assert.Single(Regex.Matches(form.Html, "must not be empty"));

        await form.Call("Save");
        Assert.Equal(2, Regex.Matches(form.Html, "must not be empty").Count);
        Assert.True(form.Effects.GetProperty("redirect").ValueKind == JsonValueKind.Null);

        var notAnImage = await form.Upload("notes.txt", "hello"u8.ToArray(), "text/plain");
        await form.Set(new { Cover = notAnImage });
        Assert.Contains("The cover must be an image.", form.Html);

        var cover = await form.Upload("cover.png", Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII="), "image/png");
        await form.Set(new { Title = "Live post", Body = "Written live.", Cover = cover });
        Assert.Contains("cover.png (0 KB)", form.Html);
        Assert.DoesNotContain("must not be empty", form.Html);

        Assert.Equal(HttpStatusCode.OK, (await form.Call("Save")).StatusCode);
        var redirect = form.Effects.GetProperty("redirect").GetString()!;
        Assert.Matches(@"^/posts/\d+$", redirect);

        var show = await author.GetStringAsync(redirect);
        Assert.Contains("Post created.", show);
        Assert.Matches(@"<img src=""/storage/covers/\w+\.png""", show);
        Assert.Equal("Your post \"Live post\" is live", app.LastMailTo("live-form@example.com").Subject);

        // A forged upload token is refused.
        Assert.Equal(HttpStatusCode.BadRequest, (await form.Set(new { Cover = "forged" })).StatusCode);
    }

    [Fact]
    public async Task Covers_reject_active_content_and_use_the_detected_image_extension()
    {
        var author = await app.SignUp("safe-cover@example.com");
        var form = await LiveDriver.Find(author, "/posts/create", "post-form");
        foreach (var (name, bytes) in new[]
        {
            ("cover.html", "<html><script>alert(1)</script></html>"u8.ToArray()),
            ("cover.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"u8.ToArray()),
            ("truncated.png", new byte[] { 0x89, 0x50, 0x4e, 0x47 }),
        })
        {
            var token = await form.Upload(name, bytes, "image/png");
            await form.Set(new { Title = "Unsafe cover", Body = "Body", Cover = token });
            await form.Call("Save");
            Assert.Contains("The cover must be an image.", form.Html);
            Assert.Equal(JsonValueKind.Null, form.Effects.GetProperty("redirect").ValueKind);
        }
        await app.AssertDatabaseMissing("posts", new { title = "Unsafe cover" });

        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
        var image = await form.Upload("cover.html", png, "text/html");
        await form.Set(new { Title = "Safe cover", Body = "Body", Cover = image });
        await form.Call("Save");
        var show = await author.GetStringAsync(form.Effects.GetProperty("redirect").GetString()!);
        var path = Regex.Match(show, @"<img src=""(/storage/covers/\w+\.png)""").Groups[1].Value;
        Assert.NotEmpty(path);
        var response = await author.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(png, await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Post_search_filters_paginates_and_deletes_with_the_policy()
    {
        var owner = await app.SignUp("searcher@example.com");
        for (var i = 1; i <= 12; i++)
            await owner.Submit("/posts/create", "/posts", new() { ["Title"] = $"Searchable {i:00}", ["Body"] = "Body." });
        await owner.Submit("/posts/create", "/posts", new() { ["Title"] = "Unique zebra", ["Body"] = "Body." });

        var search = await LiveDriver.Find(owner, "/posts", "post-search");
        await search.Set(new { Search = "zebra" });
        Assert.Contains("Unique zebra", search.Html);
        Assert.DoesNotContain("Searchable", search.Html);

        await search.Set(new { Search = "Searchable" });
        Assert.Contains("Older &rarr;", search.Html);
        await search.Call("GoToPage", 2);
        Assert.Equal(2, (int)search.Data["Page"]!);
        Assert.Equal(2, Regex.Matches(search.Html, "Searchable 0[12]").Count);

        await search.Set(new { Search = "Searchable 0" });   // a new search goes back to page 1
        Assert.Equal(1, (int)search.Data["Page"]!);

        var id = long.Parse(Regex.Match(search.Html, @"live:click=""Delete\((\d+)\)""").Groups[1].Value);
        var strangerBrowser = await app.SignUp("stranger-search@example.com");
        Assert.DoesNotContain("live:click=\"Delete(", await strangerBrowser.GetStringAsync("/posts"));
        var stranger = await LiveDriver.Find(strangerBrowser, "/posts", "post-search");
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.Call("Delete", id)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await search.Call("Delete", id)).StatusCode);
        Assert.Equal("post-deleted", search.Effects.GetProperty("dispatches")[0].GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync($"/posts/{id}")).StatusCode);
    }

    [Fact]
    public async Task Events_from_one_component_refresh_another()
    {
        var owner = await app.SignUp("events@example.com");
        await owner.Submit("/posts/create", "/posts", new() { ["Title"] = "Evented", ["Body"] = "Body." });

        var components = await LiveDriver.On(owner, "/notifications");
        var bell = components.Single(c => (string?)c.Memo["name"] == "notification-bell");
        var list = components.Single(c => (string?)c.Memo["name"] == "notification-list");
        Assert.Contains("notifications-read", bell.Memo["listeners"]!.AsArray().Select(x => (string?)x));

        await list.Call("MarkAllRead");
        var dispatch = list.Effects.GetProperty("dispatches")[0];
        Assert.Equal("notifications-read", dispatch.GetProperty("name").GetString());

        // live.js sends the event to every listening component.
        await bell.Call("__dispatch", "notifications-read", null);
        Assert.Contains("data-unread=\"0\"", bell.Html);
    }
}

[Collection("app")]
public class LiveSingleFileComponentTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task A_single_file_component_renders_and_handles_actions()
    {
        var counter = await LiveDriver.Find(app.Browser(), "/_testing/live-features", "sfc-counter");
        Assert.Equal(0, (int)counter.Data["Count"]!);
        Assert.Equal(2, (int)counter.Data["Step"]!);

        (await counter.Call("Increment")).EnsureSuccessStatusCode();
        Assert.Contains("<span data-count>2</span>", counter.Html);
        Assert.Contains("<span data-label>2 x 2</span>", counter.Html);
        Assert.Contains("live:click=\"Reset\"", counter.Html);

        (await counter.Call("Reset")).EnsureSuccessStatusCode();
        Assert.Contains("<span data-count>0</span>", counter.Html);
        Assert.DoesNotContain("live:click=\"Reset\"", counter.Html);
    }

    [Fact]
    public void The_class_comes_from_the_code_block()
    {
        var type = typeof(SampleApp.LiveComponents.SfcCounter);
        Assert.True(type.IsSubclassOf(typeof(LiveComponent)));
        Assert.Equal("sfc-counter", type.GetCustomAttributes(typeof(LiveNameAttribute), false).Cast<LiveNameAttribute>().Single().Name);
        Assert.True(type.GetProperty("Step")!.IsDefined(typeof(LockedAttribute), false));
    }
}

[Collection("app")]
public class LiveRouteMatchTest(BlogApp app) : IClassFixture<BlogApp>
{
    static void SetRoute(JsonNode root, Action<JsonObject> edit) => edit(root["memo"]!["route"]!.AsObject());

    [Fact]
    public async Task A_path_that_resolves_to_another_route_is_refused_as_expired()
    {
        var counter = await LiveDriver.Find(app.Browser(), "/", "counter-group");
        Assert.Equal(HttpStatusCode.OK, (await counter.Call("$refresh")).StatusCode);

        // The home page's route identity, with another page's path: the router now resolves it to /ui.
        var moved = counter.Resigned(app.Services, root => SetRoute(root, r => r["path"] = "/ui"));
        var refused = await moved.Call("$refresh");
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        Assert.True((await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("expired").GetBoolean());

        // A path no route matches any more.
        var gone = counter.Resigned(app.Services, root => SetRoute(root, r => r["path"] = "/no-such-page"));
        Assert.Equal(HttpStatusCode.NotFound, (await gone.Call("$refresh")).StatusCode);

        // A route that was renamed or redefined since the page was rendered.
        var renamed = counter.Resigned(app.Services, root => SetRoute(root, r => r["route"] = "old-home|/"));
        Assert.Equal(HttpStatusCode.NotFound, (await renamed.Call("$refresh")).StatusCode);
    }

    [Fact]
    public async Task The_middleware_comes_from_the_route_as_it_is_defined_now()
    {
        // A snapshot that recorded the settings page without any middleware: the route's auth middleware still runs.
        var counter = await LiveDriver.Find(app.Browser(), "/", "counter-group");
        var settings = counter.Resigned(app.Services, root => SetRoute(root, r => { r["path"] = "/settings"; r["route"] = "settings|/settings"; }));
        var refused = await settings.Call("$refresh");
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        Assert.Equal("/login", settings.Effects.GetProperty("redirect").GetString());
    }

    [Fact]
    public async Task Literal_segments_and_parameters_resolve_like_the_router()
    {
        var author = await app.SignUp("live-route-match@example.com");
        var form = await LiveDriver.Find(author, "/posts/create", "post-form");
        Assert.Equal(HttpStatusCode.OK, (await form.Call("$refresh")).StatusCode);

        // /posts/create is the create route, not /posts/{post}; /posts/7 is the show route.
        var show = form.Resigned(app.Services, root => SetRoute(root, r => r["path"] = "/posts/7"));
        Assert.Equal(HttpStatusCode.NotFound, (await show.Call("$refresh")).StatusCode);
        var asShow = form.Resigned(app.Services, root => SetRoute(root, r => { r["path"] = "/posts/7"; r["route"] = "posts.show|/posts/{post}"; }));
        Assert.Equal(HttpStatusCode.OK, (await asShow.Call("$refresh")).StatusCode);
    }

    [Fact]
    public async Task Snapshots_from_before_route_identities_keep_their_stored_middleware()
    {
        var counter = await LiveDriver.Find(app.Browser(), "/", "counter-group");
        var legacy = counter.Resigned(app.Services, root => SetRoute(root, r => { r.Remove("route"); r.Remove("method"); r["middleware"] = new JsonArray("auth"); }));
        Assert.Equal(HttpStatusCode.OK, (await legacy.Call("$refresh")).StatusCode);
        Assert.Equal("/login", legacy.Effects.GetProperty("redirect").GetString());

        var noRoute = counter.Resigned(app.Services, root => root["memo"]!.AsObject().Remove("route"));
        Assert.Equal(HttpStatusCode.OK, (await noRoute.Call("$refresh")).StatusCode);
    }
}
