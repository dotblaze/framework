using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.DataProtection;
using DotBlaze;
using SampleApp.Models;

namespace SampleApp.Tests;

public sealed class TrustedHostApp : BlogApp
{
    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services => services.Configure<TrustHostsOptions>(options => options.Hosts = ["localhost"]));
    }
}

[Collection("app")]
public class SecurityRegressionTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Cookie_api_writes_need_csrf_even_with_a_bearer_header()
    {
        var browser = await app.SignUp("csrf-regression@example.test");
        foreach (var bearer in new[] { false, true })
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/posts") {
                Content = new FormUrlEncodedContent(new Dictionary<string,string> { ["Title"]="Rejected CSRF", ["Body"]="Body" })
            };
            if (bearer) request.Headers.Authorization = new("Bearer", "invalid");
            Assert.Equal((HttpStatusCode)419, (await browser.SendAsync(request)).StatusCode);
        }
        await app.AssertDatabaseMissing("posts", new { title = "Rejected CSRF" });
        Assert.Equal(HttpStatusCode.Created, (await browser.Submit("/posts/create", "/api/posts", new() { ["Title"]="Valid CSRF", ["Body"]="Body" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/user")).StatusCode);
        var anonymous = app.Browser();
        anonymous.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/posts", new { title="No user", body="Body" })).StatusCode);
    }

    [Fact]
    public async Task Reset_password_revokes_existing_login_but_new_login_works()
    {
        var browser = await app.SignUp("reset-regression@example.test");
        var user = await app.Run(() => User.Where(u => u.Email == "reset-regression@example.test").FirstOrFail());
        var token = await app.Run(() => Password.CreateToken(user));
        var guest = app.Browser();
        var reset = await guest.Submit($"/reset-password/{token}?email={user.Email}", "/reset-password", new() {
            ["Email"]=user.Email, ["Token"]=token, ["Password"]="new-password-123", ["PasswordConfirmation"]="new-password-123"
        });
        Assert.Equal("/login", reset.Location());
        browser.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/user")).StatusCode);
        browser.DefaultRequestHeaders.Accept.Clear();
        Assert.Equal("/login", (await browser.GetAsync("/posts")).Location());
        Assert.Equal("/posts", (await guest.Submit("/login", "/login", new() { ["Email"]=user.Email, ["Password"]="new-password-123" })).Location());
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync("/posts")).StatusCode);
    }

    [Fact]
    public async Task Legacy_login_tickets_without_a_password_stamp_are_rejected()
    {
        var user = await app.Run(() => User.Factory().Create());
        var scheme = CookieAuthenticationDefaults.AuthenticationScheme;
        var format = new TicketDataFormat(app.Services.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationMiddleware", scheme, "v2"));
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())], scheme));
        var ticket = new AuthenticationTicket(principal, new AuthenticationProperties {
            IssuedUtc = Date.UtcNow, ExpiresUtc = Date.UtcNow.AddHours(1),
        }, scheme);
        var client = app.Server.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", ".dotblaze.auth=" + format.Protect(ticket));
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/user")).StatusCode);
    }

    [Fact]
    public async Task Two_factor_accounts_cannot_exchange_password_alone_for_api_tokens()
    {
        var user = await app.Run(async () => {
            var u = await User.Factory().Create();
            await TwoFactor.Enable(u);
            Assert.True(await TwoFactor.Confirm(u, Totp.Code(TwoFactor.Secret(u), Date.UtcNow)));
            return u;
        });
        var response = await app.Browser().PostAsJsonAsync("/api/tokens", new { email=user.Email, password="password", deviceName="test" });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, await app.Run(() => user.Tokens().Count()));
    }
}

[Collection("app")]
public class TrustedHostRegressionTest(TrustedHostApp app) : IClassFixture<TrustedHostApp>
{
    [Fact]
    public async Task Untrusted_host_cannot_send_a_password_reset_email()
    {
        await app.SignUp("host-regression@example.test");
        var count = app.Outbox.Count;
        var client = app.Browser();
        client.DefaultRequestHeaders.Host = "attacker.example.test";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/forgot-password", new FormUrlEncodedContent(new Dictionary<string,string> { ["Email"]="host-regression@example.test" }))).StatusCode);
        Assert.Equal(count, app.Outbox.Count);
        client.DefaultRequestHeaders.Host = "localhost";
        Assert.Equal(HttpStatusCode.Redirect, (await client.Submit("/forgot-password", "/forgot-password", new() { ["Email"]="host-regression@example.test" })).StatusCode);
        Assert.Contains("http://localhost/reset-password/", app.LastMailTo("host-regression@example.test").TextBody);
    }
}
