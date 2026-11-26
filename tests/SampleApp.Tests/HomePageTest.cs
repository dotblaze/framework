using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;
using DotBlaze;

namespace SampleApp.Tests;

/// <summary>
/// SampleApp on a fresh database. Driver: env DOTBLAZE_TEST_DB (sqlite by default); connection settings
/// for other drivers come from env vars such as database__connections__pgsql__host (see CI).
/// </summary>
public class BlogApp : WebApplicationFactory<Program>, IAsyncLifetime
{
    readonly string dir = Directory.CreateTempSubdirectory("dotblaze-sample-").FullName;

    protected virtual string QueueConnection => "sync";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("database:default", Environment.GetEnvironmentVariable("DOTBLAZE_TEST_DB") ?? "sqlite");
        builder.UseSetting("database:connections:sqlite:database", Path.Combine(dir, "test.db"));
        builder.UseSetting("hashing:iterations", "1000");
        builder.UseSetting("queue:default", QueueConnection);
        builder.UseSetting("mail:default", "array");
        builder.UseSetting("app:url", "http://localhost");
    }

    public Task InitializeAsync() =>
        ServiceScope.Run(Services, () => ServiceScope.Current.GetRequiredService<Migrator>().Fresh());

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;

    public HttpClient Browser() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    /// <summary>A browser whose cookies the test can read (e.g. to pass the login cookie to a SignalR client).</summary>
    public (HttpClient Client, CookieContainer Cookies) BrowserWithCookies()
    {
        var cookies = new CookieContainer();
        return (CreateDefaultClient(new CookieContainerHandler(cookies)), cookies);
    }

    /// <summary>Mail sent through the "array" mailer.</summary>
    public IReadOnlyList<MimeMessage> Outbox => Services.GetRequiredService<ArrayTransport>().Messages;

    public MimeMessage LastMailTo(string email) =>
        Outbox.LastOrDefault(m => m.To.Mailboxes.Any(a => a.Address == email)) ?? throw new Xunit.Sdk.XunitException($"No mail to {email}.");

    /// <summary>The path of the first link in the mail's text part that starts with <paramref name="path"/>.</summary>
    public string LinkIn(MimeMessage mail, string path)
    {
        var match = Regex.Match(mail.TextBody ?? "", $@"http://localhost({Regex.Escape(path)}\S*)");
        Assert.True(match.Success, $"No {path} link in: {mail.TextBody}");
        return match.Groups[1].Value;
    }

    /// <summary>Register and verify the email by following the link in the verification mail.</summary>
    public async Task<HttpClient> SignUp(string email, HttpClient? browser = null)
    {
        browser ??= Browser();
        var registered = await browser.Submit("/register", "/register", Registration(email));
        Assert.Equal("/posts", registered.Location());
        var verified = await browser.GetAsync(LinkIn(LastMailTo(email), "/verify-email/"));
        Assert.Equal("/posts?verified=1", verified.Location());
        return browser;
    }

    public static Dictionary<string, string> Registration(string email) => new()
    {
        ["Name"] = "Ali",
        ["Email"] = email,
        ["Password"] = "password123",
        ["PasswordConfirmation"] = "password123",
    };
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
    static Dictionary<string, string> Registration(string email) => BlogApp.Registration(email);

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
    public async Task Api_routes_return_json_with_rate_limit_headers()
    {
        var author = await app.SignUp("api@example.com");
        await author.Submit("/posts/create", "/posts", new() { ["Title"] = "From the API", ["Body"] = "Body" });

        var guest = app.Browser();
        var list = await guest.GetAsync("/api/posts");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal("60", list.Headers.GetValues("X-RateLimit-Limit").Single());
        Assert.Equal("59", list.Headers.GetValues("X-RateLimit-Remaining").Single());
        var json = System.Text.Json.JsonDocument.Parse(await list.Content.ReadAsStringAsync()).RootElement;
        var first = json.GetProperty("items")[0];
        Assert.Equal("From the API", first.GetProperty("title").GetString());

        var show = await guest.GetStringAsync("/api/posts/" + first.GetProperty("id").GetInt64());
        Assert.Contains("\"title\":\"From the API\"", show);
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync("/api/posts/999999")).StatusCode);

        // Other tests in this class expect no posts.
        await ServiceScope.Run(app.Services, () => DB.Table("posts").Where("title", "From the API").Delete());
    }

    [Fact]
    public async Task Post_without_csrf_token_is_rejected()
    {
        var response = await app.Browser().PostAsync("/register", new FormUrlEncodedContent(Registration("csrf@example.com")));
        Assert.Equal((HttpStatusCode)419, response.StatusCode);
        Assert.Equal("419 | Page Expired", await response.Content.ReadAsStringAsync());

        var json = new HttpRequestMessage(HttpMethod.Post, "/register") { Content = new FormUrlEncodedContent(Registration("csrf@example.com")) };
        json.Headers.Accept.ParseAdd("application/json");
        var jsonResponse = await app.Browser().SendAsync(json);
        Assert.Equal((HttpStatusCode)419, jsonResponse.StatusCode);
        Assert.Contains("CSRF token mismatch.", await jsonResponse.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Register_write_edit_delete_and_ownership()
    {
        var owner = await app.SignUp("owner@example.com");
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
        Assert.Contains("Edit</a>", show);

        var updated = await owner.Submit(postUrl + "/edit", postUrl, new() { ["_method"] = "PUT", ["Title"] = "Hello again", ["Body"] = "Edited." });
        Assert.Equal(postUrl, updated.Location());
        Assert.Contains("Hello again", await owner.GetStringAsync("/posts"));

        var stranger = await app.SignUp("stranger@example.com");
        Assert.DoesNotContain("Edit</a>", await stranger.GetStringAsync(postUrl));   // @if (await Can("update", Model))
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
        await app.SignUp("login@example.com");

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
