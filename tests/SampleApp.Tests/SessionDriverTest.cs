using System.Net;
using DotBlaze;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

namespace SampleApp.Tests;

public sealed class SessionDriverApp(string driver) : BlogApp
{
    protected override void Settings(IDictionary<string, string?> settings)
    {
        base.Settings(settings);
        settings["session:driver"] = driver;
        settings["session:lifetime"] = "10";
        settings["session:connection"] = "";
        settings["database:redis:default:host"] = Environment.GetEnvironmentVariable("DOTBLAZE_TEST_REDIS") ?? "localhost";
        settings["session:prefix"] = $"session-test:{Guid.NewGuid():N}:";
    }
}

[Collection("app")]
public class SessionDriverTest
{
    static readonly Uri Origin = new("http://localhost");
    static string Cookie(CookieContainer cookies) => cookies.GetCookies(Origin)[".dotblaze.session"]!.Value;

    static async Task<HttpResponseMessage> Replay(BlogApp app, string cookie)
    {
        using var raw = app.Server.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/posts");
        request.Headers.Add("Cookie", ".dotblaze.session=" + cookie);
        return await raw.SendAsync(request);
    }

    [Theory]
    [InlineData("memory")]
    [InlineData("database")]
    [InlineData("cookie")]
    [InlineData("redis")]
    public async Task Login_uses_session_and_keeps_data_with_rotation_and_expiry(string driver)
    {
        if (driver == "redis" && Environment.GetEnvironmentVariable("DOTBLAZE_TEST_REDIS") is null) return;
        using var app = new SessionDriverApp(driver);
        await app.InitializeAsync();
        var (browser, cookies) = app.BrowserWithCookies();
        await browser.GetAsync("/?lang=id");
        var before = Cookie(cookies);
        await app.SignUp("session@example.com", browser);
        var authenticated = Cookie(cookies);
        Assert.NotEqual(before, authenticated);
        Assert.Null(cookies.GetCookies(Origin)[".dotblaze.auth"]);
        Assert.Contains("Selamat datang di SampleApp", await browser.GetStringAsync("/"));
        Assert.Equal(HttpStatusCode.Redirect, (await Replay(app, before)).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await Replay(app, "forged")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/posts")).StatusCode);

        if (driver == "redis")
        {
            // Redis uses its own wall clock, not Date.Freeze.
            var id = app.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("DotBlaze.Session").Unprotect(authenticated);
            var config = app.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>();
            var redis = app.Services.GetRequiredService<DotBlaze.Drivers.RedisConnections>().Connection();
            Assert.InRange((await redis.KeyTimeToLiveAsync(config["session:prefix"] + id))!.Value.TotalMinutes, 9, 10);
            await redis.KeyExpireAsync(config["session:prefix"] + id, TimeSpan.Zero);
            Assert.Equal(HttpStatusCode.Redirect, (await Replay(app, authenticated)).StatusCode);
        }
        else
        {
            using (Date.Freeze(Date.UtcNow.AddMinutes(11)))
                Assert.Equal(HttpStatusCode.Redirect, (await Replay(app, authenticated)).StatusCode);
        }
    }

    [Theory]
    [InlineData("memory")]
    [InlineData("database")]
    [InlineData("cookie")]
    [InlineData("redis")]
    public async Task Logout_and_password_changes_remove_authentication(string driver)
    {
        if (driver == "redis" && Environment.GetEnvironmentVariable("DOTBLAZE_TEST_REDIS") is null) return;
        using var app = new SessionDriverApp(driver);
        await app.InitializeAsync();
        var (browser, cookies) = app.BrowserWithCookies();
        await app.SignUp("logout@example.com", browser);
        var old = Cookie(cookies);
        await browser.Submit("/posts", "/logout", []);
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/posts")).StatusCode);
        // Client-side sessions cannot revoke copies of an old cookie on the server.
        Assert.Equal(driver == "cookie" ? HttpStatusCode.OK : HttpStatusCode.Redirect, (await Replay(app, old)).StatusCode);
        await browser.Submit("/login", "/login", new() { ["Email"] = "logout@example.com", ["Password"] = "password123" });
        await app.Run(async () =>
        {
            var user = await Models.User.Where(u => u.Email == "logout@example.com").FirstOrFail();
            user.Password = Hash.Make("changed-password");
            await user.Save();
        });
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/posts")).StatusCode);
    }

    [Fact]
    public async Task Database_sessions_are_separate_from_cache_and_deleting_the_row_revokes_login()
    {
        using var app = new SessionDriverApp("database");
        await app.InitializeAsync();
        var (browser, cookies) = app.BrowserWithCookies();
        await app.SignUp("database-session@example.com", browser);
        var id = app.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("DotBlaze.Session").Unprotect(Cookie(cookies));
        await app.Run(async () =>
        {
            var row = await DB.Table("sessions").Where("id", id).First();
            Assert.NotNull(row);
            var user = await Models.User.Where(u => u.Email == "database-session@example.com").FirstOrFail();
            Assert.Equal(user.Id.ToString(), row["user_id"]?.ToString());
            Assert.Contains("auth.user_id", row["payload"]!.ToString());
            await Cache.Flush();
        });
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/posts")).StatusCode);
        await app.Run(() => DB.Table("sessions").Where("id", id).Delete());
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/posts")).StatusCode);
    }

    [Theory]
    [InlineData("memory")]
    [InlineData("database")]
    [InlineData("cookie")]
    [InlineData("redis")]
    public async Task Remember_cookie_restores_a_new_session_and_logout_revokes_it(string driver)
    {
        if (driver == "redis" && Environment.GetEnvironmentVariable("DOTBLAZE_TEST_REDIS") is null) return;
        using var app = new SessionDriverApp(driver);
        await app.InitializeAsync();
        await app.SignUp("remember-session@example.com");
        var (browser, cookies) = app.BrowserWithCookies();
        await browser.Submit("/login", "/login", new() { ["Email"] = "remember-session@example.com", ["Password"] = "password123", ["Remember"] = "true" });
        var remember = cookies.GetCookies(Origin)[".dotblaze.remember"]!.Value;
        var (returning, returningCookies) = app.BrowserWithCookies();
        returningCookies.Add(Origin, new System.Net.Cookie(".dotblaze.remember", remember, "/"));
        Assert.Equal(HttpStatusCode.OK, (await returning.GetAsync("/posts")).StatusCode);
        Assert.NotNull(returningCookies.GetCookies(Origin)[".dotblaze.session"]);
        await returning.Submit("/posts", "/logout", []);
        using var raw = app.Server.CreateClient();
        raw.DefaultRequestHeaders.Add("Cookie", ".dotblaze.remember=" + remember);
        Assert.Equal(HttpStatusCode.Redirect, (await raw.GetAsync("/posts")).StatusCode);
    }

    [Fact]
    public async Task Cookie_driver_chunks_large_payloads_and_rejects_missing_chunks()
    {
        using var app = new SessionDriverApp("cookie");
        await app.InitializeAsync();
        var (browser, cookies) = app.BrowserWithCookies();
        await app.SignUp("cookie@example.com", browser);
        Assert.Equal(0, await app.Run(() => DB.Table("sessions").Count()));
        var protector = app.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("DotBlaze.Session");
        var json = System.Text.Json.Nodes.JsonNode.Parse(protector.Unprotect(Cookie(cookies)))!;
        json["Data"]!["large"] = new string('x', 8000);
        var payload = protector.Protect(json.ToJsonString());
        var chunks = payload.Chunk(3000).Select(c => new string(c)).ToArray();
        cookies.Add(Origin, new System.Net.Cookie(".dotblaze.session", "chunks-" + chunks.Length, "/"));
        for (var i = 0; i < chunks.Length; i++)
            cookies.Add(Origin, new System.Net.Cookie(".dotblaze.sessionC" + (i + 1), chunks[i], "/"));
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/posts")).StatusCode);
        Assert.StartsWith("chunks-", Cookie(cookies));
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/posts")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await Replay(app, Cookie(cookies))).StatusCode);
    }
}
