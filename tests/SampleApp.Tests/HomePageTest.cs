using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using DotBlaze;

namespace SampleApp.Tests;

/// <summary>
/// SampleApp on a fresh database. Driver: env DOTBLAZE_TEST_DB (sqlite by default); connection settings
/// for other drivers come from env vars such as database__connections__pgsql__host (see CI).
/// </summary>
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

/// <summary>Both classes reset the same database server in CI, so they run one at a time.</summary>
[CollectionDefinition("app", DisableParallelization = true)]
public sealed class AppCollection;

public static class BrowserExtensions
{
    /// <summary>GET the page with the form (for its CSRF token and as Referer), then POST the fields.</summary>
    public static async Task<HttpResponseMessage> Submit(this HttpClient client, string formPage, string action, Dictionary<string, string> fields, bool json = false)
    {
        var html = await client.GetStringAsync(formPage);
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        Assert.False(string.IsNullOrEmpty(token), $"No CSRF token on {formPage}");

        var request = new HttpRequestMessage(HttpMethod.Post, action)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>(fields) { ["__RequestVerificationToken"] = token }),
        };
        request.Headers.Referrer = new Uri(client.BaseAddress!, formPage);
        if (json) request.Headers.Accept.ParseAdd("application/json");
        return await client.SendAsync(request);
    }

    public static string Location(this HttpResponseMessage response) => response.Headers.Location!.OriginalString;
}

[Collection("app")]
public class HomePageTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Home_renders_layout_view_and_config()
    {
        var html = await app.Browser().GetStringAsync("/");

        Assert.Contains("Welcome to SampleApp", html);
        Assert.Contains("<title>Home · SampleApp</title>", html);
        Assert.Contains("href=\"/login\"", html);
    }
}

[Collection("app")]
public class BlogFlowTest(BlogApp app) : IClassFixture<BlogApp>
{
    static Dictionary<string, string> Registration(string email) => new()
    {
        ["Name"] = "Ali",
        ["Email"] = email,
        ["Password"] = "password123",
        ["PasswordConfirmation"] = "password123",
    };

    [Fact]
    public async Task Guests_are_redirected_to_login()
    {
        var response = await app.Browser().GetAsync("/posts/create");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/login", response.Location());
    }

    [Fact]
    public async Task Validation_errors_redirect_back_with_old_input_but_not_password()
    {
        var browser = app.Browser();
        var response = await browser.Submit("/register", "/register", new()
        {
            ["Name"] = "Budi", ["Email"] = "not-an-email", ["Password"] = "short", ["PasswordConfirmation"] = "other",
        });
        Assert.Equal("/register", response.Location());

        var html = await browser.GetStringAsync("/register");
        Assert.Contains("value=\"Budi\"", html);
        Assert.Contains("value=\"not-an-email\"", html);
        Assert.DoesNotContain("value=\"short\"", html);
        Assert.Contains("is not a valid email address", html);
        Assert.Contains("The passwords do not match.", html);

        // Flash data lasts one request.
        Assert.DoesNotContain("value=\"Budi\"", await browser.GetStringAsync("/register"));
    }

    [Fact]
    public async Task Flash_data_expires_after_one_request_even_when_unread()
    {
        var browser = app.Browser();
        await browser.Submit("/register", "/register", new() { ["Name"] = "Citra", ["Email"] = "bad" });

        await browser.GetStringAsync("/");   // a page that never reads the errors or old input
        Assert.DoesNotContain("value=\"Citra\"", await browser.GetStringAsync("/register"));
    }

    [Fact]
    public async Task Json_requests_get_422_with_errors()
    {
        var response = await app.Browser().Submit("/register", "/register", new() { ["Email"] = "x" }, json: true);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("\"errors\"", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Post_without_csrf_token_is_rejected()
    {
        var response = await app.Browser().PostAsync("/register", new FormUrlEncodedContent(Registration("csrf@example.com")));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Register_write_edit_delete_and_ownership()
    {
        var owner = app.Browser();
        var registered = await owner.Submit("/register", "/register", Registration("owner@example.com"));
        Assert.Equal("/posts", registered.Location());
        Assert.Contains("No posts yet", await owner.GetStringAsync("/posts"));

        var duplicate = await app.Browser().Submit("/register", "/register", Registration("owner@example.com"));
        Assert.Equal("/register", duplicate.Location());

        var invalid = await owner.Submit("/posts/create", "/posts", new() { ["Title"] = "", ["Body"] = "Body text" });
        Assert.Equal("/posts/create", invalid.Location());
        var form = await owner.GetStringAsync("/posts/create");
        Assert.Contains("Body text", form);
        Assert.Contains("must not be empty", form);

        var created = await owner.Submit("/posts/create", "/posts", new() { ["Title"] = "Hello DotBlaze", ["Body"] = "First post." });
        var postUrl = created.Location();
        Assert.Matches(@"^/posts/\d+$", postUrl);
        var show = await owner.GetStringAsync(postUrl);
        Assert.Contains("Hello DotBlaze", show);
        Assert.Contains("Post created.", show);
        Assert.Contains("by Ali", show);

        var updated = await owner.Submit(postUrl + "/edit", postUrl, new() { ["_method"] = "PUT", ["Title"] = "Hello again", ["Body"] = "Edited." });
        Assert.Equal(postUrl, updated.Location());
        Assert.Contains("Hello again", await owner.GetStringAsync("/posts"));

        var stranger = app.Browser();
        await stranger.Submit("/register", "/register", Registration("stranger@example.com"));
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync(postUrl + "/edit")).StatusCode);
        var hijack = await stranger.Submit("/posts", postUrl, new() { ["_method"] = "DELETE" });
        Assert.Equal(HttpStatusCode.Forbidden, hijack.StatusCode);

        var deleted = await owner.Submit(postUrl, postUrl, new() { ["_method"] = "DELETE" });
        Assert.Equal("/posts", deleted.Location());
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(postUrl)).StatusCode);
    }

    [Fact]
    public async Task Login_failure_then_success_redirects_to_intended_page()
    {
        await app.Browser().Submit("/register", "/register", Registration("login@example.com"));

        var browser = app.Browser();
        Assert.Equal("/login", (await browser.GetAsync("/posts/create")).Location());

        var wrong = await browser.Submit("/login", "/login", new() { ["Email"] = "login@example.com", ["Password"] = "wrong-password" });
        Assert.Equal("/login", wrong.Location());
        var page = await browser.GetStringAsync("/login");
        Assert.Contains("These credentials do not match our records.", page);
        Assert.Contains("value=\"login@example.com\"", page);

        await browser.GetAsync("/posts/create");   // the intended URL is remembered again
        var ok = await browser.Submit("/login", "/login", new() { ["Email"] = "login@example.com", ["Password"] = "password123" });
        Assert.Equal("/posts/create", ok.Location());

        Assert.Equal("/", (await browser.GetAsync("/login")).Location());   // guests only
        var logout = await browser.Submit("/posts", "/logout", []);
        Assert.Equal("/", logout.Location());
        Assert.Equal("/login", (await browser.GetAsync("/posts")).Location());
    }
}
