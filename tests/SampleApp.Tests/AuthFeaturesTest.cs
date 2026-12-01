using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using DotBlaze;

namespace SampleApp.Tests;

[Collection("app")]
public class EmailVerificationTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Unverified_users_must_follow_the_signed_link()
    {
        var browser = app.Browser();
        await browser.Submit("/register", "/register", BlogApp.Registration("verify@example.com"));
        Assert.Equal("/verify-email", (await browser.GetAsync("/posts")).Location());
        Assert.Contains("Verify your email address", await browser.GetStringAsync("/verify-email"));

        var mail = app.LastMailTo("verify@example.com");
        Assert.Equal("Verify Email Address", mail.Subject);
        var link = app.LinkIn(mail, "/verify-email/");
        Assert.Contains("expires=", link);

        // Tampered links and other users' links are refused.
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync(link.Replace("/verify-email/", "/verify-email/9"))).StatusCode);
        var other = app.Browser();
        await other.Submit("/register", "/register", BlogApp.Registration("other-verify@example.com"));
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(link)).StatusCode);
        Assert.Equal("/login", (await app.Browser().GetAsync(link)).Location());   // "auth" runs first

        var resent = await browser.Submit("/verify-email", "/email/verification-notification", []);
        Assert.Equal("/verify-email", resent.Location());
        Assert.Contains("A new verification link has been sent", await browser.GetStringAsync("/verify-email"));

        Assert.Equal("/posts?verified=1", (await browser.GetAsync(link)).Location());
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/posts")).StatusCode);
        Assert.Equal("/posts", (await browser.GetAsync("/verify-email")).Location());
    }

    [Fact]
    public async Task Resending_the_link_is_throttled_to_six_per_minute()
    {
        var browser = app.Browser();
        await browser.Submit("/register", "/register", BlogApp.Registration("throttle@example.com"));
        for (var i = 1; i <= 6; i++)
        {
            var sent = await browser.Submit("/verify-email", "/email/verification-notification", []);
            Assert.Equal(HttpStatusCode.Redirect, sent.StatusCode);
            Assert.Equal((6 - i).ToString(), sent.Headers.GetValues("X-RateLimit-Remaining").Single());
        }

        var refused = await browser.Submit("/verify-email", "/email/verification-notification", []);
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.InRange(int.Parse(refused.Headers.GetValues("Retry-After").Single()), 1, 60);
        Assert.Contains("<strong>429</strong> Too Many Requests", await refused.Content.ReadAsStringAsync());

        // Another user has their own count.
        var other = app.Browser();
        await other.Submit("/register", "/register", BlogApp.Registration("throttle-other@example.com"));
        Assert.Equal(HttpStatusCode.Redirect, (await other.Submit("/verify-email", "/email/verification-notification", [])).StatusCode);
    }

    [Fact]
    public async Task Form_input_is_trimmed_but_passwords_are_not()
    {
        var browser = app.Browser();
        var registered = await browser.Submit("/register", "/register", new()
        {
            ["Name"] = "  Trimmed Name  ",
            ["Email"] = "  trimmed@example.com ",
            ["Password"] = " spaced password ",
            ["PasswordConfirmation"] = " spaced password ",
        });
        Assert.Equal("/posts", registered.Location());   // the email passed validation after trimming

        string name = "";
        await ServiceScope.Run(app.Services, async () => name = (await Models.User.Where(u => u.Email == "trimmed@example.com").FirstOrFail()).Name);
        Assert.Equal("Trimmed Name", name);

        await browser.Submit("/", "/logout", []);
        var login = await browser.Submit("/login", "/login", new() { ["Email"] = "trimmed@example.com", ["Password"] = " spaced password " });
        Assert.Equal("/posts", login.Location());   // the password kept its spaces
    }
}

[Collection("app")]
public class PasswordResetFlowTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Reset_password_through_the_emailed_link()
    {
        var user = await app.SignUp("forgot@example.com");
        await user.Submit("/posts", "/logout", []);

        var guest = app.Browser();
        var unknown = await guest.Submit("/forgot-password", "/forgot-password", new() { ["Email"] = "nobody@example.com" });
        Assert.Equal("/forgot-password", unknown.Location());
        Assert.Contains("We can&#x27;t find a user with that email address.", await guest.GetStringAsync("/forgot-password"));

        var sent = await guest.Submit("/forgot-password", "/forgot-password", new() { ["Email"] = "forgot@example.com" });
        Assert.Equal("/forgot-password", sent.Location());
        Assert.Contains("We have emailed your password reset link.", await guest.GetStringAsync("/forgot-password"));

        var mail = app.LastMailTo("forgot@example.com");
        Assert.Equal("Reset Password Notification", mail.Subject);
        var link = app.LinkIn(mail, "/reset-password/");
        Assert.Contains("value=\"forgot@example.com\"", await guest.GetStringAsync(link));

        var token = link["/reset-password/".Length..link.IndexOf('?')];
        var wrong = await guest.Submit(link, "/reset-password", new()
        {
            ["Token"] = "not-the-token", ["Email"] = "forgot@example.com", ["Password"] = "new-password-1", ["PasswordConfirmation"] = "new-password-1",
        });
        Assert.Equal(link, wrong.Location());

        var reset = await guest.Submit(link, "/reset-password", new()
        {
            ["Token"] = token, ["Email"] = "forgot@example.com", ["Password"] = "new-password-1", ["PasswordConfirmation"] = "new-password-1",
        });
        Assert.Equal("/login", reset.Location());
        Assert.Contains("Your password has been reset.", await guest.GetStringAsync("/login"));

        var old = await guest.Submit("/login", "/login", new() { ["Email"] = "forgot@example.com", ["Password"] = "password123" });
        Assert.Equal("/login", old.Location());
        var ok = await guest.Submit("/login", "/login", new() { ["Email"] = "forgot@example.com", ["Password"] = "new-password-1" });
        Assert.Equal("/posts", ok.Location());
    }
}

[Collection("app")]
public class LoginSecurityTest(BlogApp app) : IClassFixture<BlogApp>
{
    static string? RememberCookie(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.FirstOrDefault(v => v.StartsWith(".dotblaze.remember=") && !v.StartsWith(".dotblaze.remember=;"))?.Split(';')[0]
            : null;

    async Task<HttpStatusCode> WithOnly(string cookie, string path)
    {
        var raw = app.Server.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Cookie", cookie);
        return (await raw.SendAsync(request)).StatusCode;
    }

    [Fact]
    public async Task Remember_me_logs_in_again_after_the_session_ends_until_logout()
    {
        await app.SignUp("remember@example.com");
        var browser = app.Browser();
        var login = await browser.Submit("/login", "/login", new() { ["Email"] = "remember@example.com", ["Password"] = "password123", ["Remember"] = "true" });
        Assert.Equal("/posts", login.Location());
        var cookie = RememberCookie(login);
        Assert.NotNull(cookie);
        Assert.Contains("expires=", login.Headers.GetValues("Set-Cookie").First(v => v.StartsWith(".dotblaze.remember=")));

        // A new browser session with only the remember cookie is logged in.
        Assert.Equal(HttpStatusCode.OK, await WithOnly(cookie, "/posts"));
        Assert.Equal(HttpStatusCode.Redirect, await WithOnly(".dotblaze.remember=forged", "/posts"));

        // Logging out cycles the token: the old cookie stops working everywhere.
        await browser.Submit("/posts", "/logout", []);
        Assert.Equal(HttpStatusCode.Redirect, await WithOnly(cookie, "/posts"));

        // Without "remember me", no long-lived cookie.
        var plain = await app.Browser().Submit("/login", "/login", new() { ["Email"] = "remember@example.com", ["Password"] = "password123" });
        Assert.Null(RememberCookie(plain));
    }

    [Fact]
    public async Task Login_is_locked_after_five_failed_attempts()
    {
        await app.SignUp("throttle@example.com");
        var browser = app.Browser();
        for (var i = 0; i < 5; i++)
            await browser.Submit("/login", "/login", new() { ["Email"] = "throttle@example.com", ["Password"] = "wrong-password" });

        var locked = await browser.Submit("/login", "/login", new() { ["Email"] = "throttle@example.com", ["Password"] = "password123" });
        Assert.Equal("/login", locked.Location());
        Assert.Matches(@"Too many login attempts\. Please try again in \d+ seconds\.", await browser.GetStringAsync("/login"));

        // Other accounts are not affected.
        await app.SignUp("not-throttled@example.com");
        var other = await app.Browser().Submit("/login", "/login", new() { ["Email"] = "not-throttled@example.com", ["Password"] = "password123" });
        Assert.Equal("/posts", other.Location());
    }
}

[Collection("app")]
public class NotificationPageTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Creating_a_post_notifies_the_author_by_mail_and_on_the_notifications_page()
    {
        var owner = await app.SignUp("author@example.com");
        await owner.Submit("/posts/create", "/posts", new() { ["Title"] = "Notified post", ["Body"] = "Body." });

        var mail = app.LastMailTo("author@example.com");
        Assert.Equal("Your post \"Notified post\" is live", mail.Subject);
        Assert.Contains("<h1 style=\"font-size: 18px;\">Your post is live</h1>", mail.HtmlBody);   // Razor view, without the site layout
        Assert.DoesNotContain("<nav", mail.HtmlBody);
        Assert.Matches(@"href=""http://localhost/posts/\d+""", mail.HtmlBody);

        var page = await owner.GetStringAsync("/notifications");
        Assert.Contains("Notified post", page);
        Assert.Contains("border-indigo-600", page);
        Assert.Contains("data-unread=\"1\"", page);

        await owner.Submit("/notifications", "/notifications/read", []);
        Assert.Contains("data-unread=\"0\"", await owner.GetStringAsync("/notifications"));
    }
}

/// <summary>The sample app with the database queue, so notifications go through jobs and a worker.</summary>
public sealed class QueuedBlogApp : BlogApp
{
    protected override string QueueConnection => "database";
}

// Phase 7 acceptance: user.Notify() through the queue reaches mail, database, and broadcast (SignalR).
[Collection("app")]
public class QueuedNotificationTest(QueuedBlogApp app) : IClassFixture<QueuedBlogApp>
{
    [Fact]
    public async Task Queued_notification_reaches_mail_database_and_broadcast()
    {
        var (browser, cookies) = app.BrowserWithCookies();
        await app.SignUp("live@example.com", browser);

        var received = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(app.Server.BaseAddress, "/broadcasting"), o =>
            {
                o.HttpMessageHandlerFactory = _ => app.Server.CreateHandler();
                o.Transports = HttpTransportType.LongPolling;
                o.Headers["Cookie"] = cookies.GetCookieHeader(app.Server.BaseAddress);
            })
            .Build();
        hub.On<JsonElement>("notification", n => received.TrySetResult(n));
        await hub.StartAsync();

        var created = await browser.Submit("/posts/create", "/posts", new() { ["Title"] = "Queued hello", ["Body"] = "Body." });
        Assert.Matches(@"^/posts/\d+$", created.Location());

        // Nothing is delivered until a worker runs the three jobs (one per channel).
        Assert.DoesNotContain(app.Outbox, m => m.Subject?.Contains("Queued hello") == true);
        Assert.Contains("No notifications yet", await browser.GetStringAsync("/notifications"));
        long jobs = 0;
        await ServiceScope.Run(app.Services, async () => jobs = await DB.Table("jobs").Count());
        Assert.Equal(3, jobs);

        var worker = app.Services.GetRequiredService<Worker>();
        while (await worker.RunNext("default")) { }

        Assert.Equal("Your post \"Queued hello\" is live", app.LastMailTo("live@example.com").Subject);
        Assert.Contains("Queued hello", await browser.GetStringAsync("/notifications"));

        var broadcast = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("PostPublished", broadcast.GetProperty("type").GetString());
        Assert.Equal("Queued hello", broadcast.GetProperty("data").GetProperty("title").GetString());
        Assert.Matches(@"^http://localhost/posts/\d+$", broadcast.GetProperty("data").GetProperty("url").GetString());
    }
}

/// <summary>The sample app with Redis for broadcasting (env DOTBLAZE_TEST_REDIS); instances with the same prefix share a backplane.</summary>
public sealed class RedisBlogApp(string prefix) : BlogApp
{
    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("database:redis:default:host", Environment.GetEnvironmentVariable("DOTBLAZE_TEST_REDIS"));
        builder.UseSetting("database:redis:default:prefix", prefix);
        builder.UseSetting("broadcasting:driver", "redis");
    }
}

[Collection("app")]
public class BroadcastBackplaneTest
{
    [Fact]
    public async Task A_notification_sent_by_one_server_reaches_a_browser_on_another()
    {
        if (Environment.GetEnvironmentVariable("DOTBLAZE_TEST_REDIS") is null) return;
        var prefix = $"dotblaze-test:{Guid.NewGuid():N}:";
        await using var web = new RedisBlogApp(prefix);
        await using var worker = new RedisBlogApp(prefix);
        await web.InitializeAsync();

        var (browser, cookies) = web.BrowserWithCookies();
        await web.SignUp("backplane@example.com", browser);
        long userId = 0;
        await ServiceScope.Run(web.Services, async () => userId = (await Models.User.Where(u => u.Email == "backplane@example.com").FirstOrFail()).Id);

        var received = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(web.Server.BaseAddress, "/broadcasting"), o =>
            {
                o.HttpMessageHandlerFactory = _ => web.Server.CreateHandler();
                o.Transports = HttpTransportType.LongPolling;
                o.Headers["Cookie"] = cookies.GetCookieHeader(web.Server.BaseAddress);
            })
            .Build();
        hub.On<JsonElement>("notification", n => received.TrySetResult(n));
        await hub.StartAsync();

        // Another server (e.g. queue:work) has no browser connections of its own: the backplane carries it.
        await ServiceScope.Run(worker.Services, () => Notification.SendNow(
            new Models.User { Id = userId, Email = "backplane@example.com" },
            new Notifications.PostPublished { Post = new Models.Post { Id = 7, Title = "Across servers" } },
            ["broadcast"]));

        var message = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("Across servers", message.GetProperty("data").GetProperty("title").GetString());

        // A server with another prefix (another app on the same Redis) does not reach this browser.
        var stray = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<JsonElement>("notification", n => stray.TrySetResult(n));
        await using var otherApp = new RedisBlogApp(prefix + "other:");
        await ServiceScope.Run(otherApp.Services, () => Notification.SendNow(
            new Models.User { Id = userId, Email = "backplane@example.com" },
            new Notifications.PostPublished { Post = new Models.Post { Id = 8, Title = "Wrong app" } },
            ["broadcast"]));
        await Assert.ThrowsAsync<TimeoutException>(() => stray.Task.WaitAsync(TimeSpan.FromSeconds(2)));
    }
}
