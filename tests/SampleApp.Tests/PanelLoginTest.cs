using System.Net;
using DotBlaze;
using SampleApp.Models;

namespace SampleApp.Tests;

[Collection("app")]
public class PanelLoginTest(BlogApp app) : IClassFixture<BlogApp>
{
    const string Login = "/admin/login";

    [Fact]
    public async Task Branded_login_returns_to_the_requested_page_and_logout_returns_to_login()
    {
        const string email = "panel-login@example.test", target = "/admin/posts?search=example";
        await app.SignUp(email);
        using var guest = app.Browser();
        Assert.Equal("/login", (await guest.GetAsync("/workspace")).Location());
        Assert.Equal(Login, (await guest.GetAsync(target)).Location());
        var form = await guest.GetStringAsync(Login);
        Assert.Contains("Sign in · Sample workspace", WebUtility.HtmlDecode(form));
        Assert.Contains("autocomplete=\"current-password\"", form);
        Assert.DoesNotContain("class=\"fi-sidebar", form);
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync("/admin/assets/panel.bundle.css")).StatusCode);
        Assert.Equal((HttpStatusCode)419, (await guest.PostAsync(Login, new FormUrlEncodedContent([]))).StatusCode);
        var signedIn = await guest.Submit(Login, Login, new() { ["email"] = email, ["password"] = "password123", ["remember"] = "true" });
        Assert.Equal(target, signedIn.Location());
        Assert.Contains(signedIn.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith(".dotblaze.remember="));
        Assert.Equal("/admin", (await guest.GetAsync(Login)).Location());
        Assert.Equal(Login, (await guest.Submit("/admin", "/admin/logout", [])).Location());
        Assert.Equal(Login, (await guest.GetAsync("/admin")).Location());
    }

    [Fact]
    public async Task Denied_accounts_receive_the_same_error_as_bad_credentials_and_remain_guests()
    {
        const string email = "panel-login-denied@example.test";
        await app.Browser().Submit("/register", "/register", BlogApp.Registration(email));
        using var guest = app.Browser();
        var fields = new Dictionary<string, string> { ["email"] = email, ["password"] = "password123", ["remember"] = "true" };
        for (var i = 0; i < 5; i++)
        {
            var response = await guest.Submit(Login, Login, fields);
            Assert.Contains("These credentials do not match our records.", await response.Content.ReadAsStringAsync());
            Assert.Equal(Login, (await guest.GetAsync("/admin")).Location());
            fields["password"] = "wrong-password";
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, (await guest.Submit(Login, Login, fields)).StatusCode);
    }

    [Fact]
    public async Task A_two_factor_account_completes_the_challenge_inside_the_panel()
    {
        const string email = "panel-login-mfa@example.test";
        await app.SignUp(email);
        var recovery = await app.Run(async () =>
        {
            var user = await User.Where(u => u.Email == email).FirstOrFail();
            await TwoFactor.Enable(user);
            Assert.True(await TwoFactor.Confirm(user, Totp.Code(TwoFactor.Secret(user), Date.UtcNow)));
            return TwoFactor.RecoveryCodes(user)[0];
        });
        using var guest = app.Browser();
        Assert.Equal(Login, (await guest.GetAsync("/admin/posts")).Location());
        Assert.Equal(Login, (await guest.Submit(Login, Login, new() { ["email"] = email, ["password"] = "password123" })).Location());
        var challenge = await guest.GetStringAsync(Login);
        Assert.Contains("Verify your identity", challenge);
        Assert.Contains("ui-control ui-otp", challenge);
        Assert.Contains("Use a recovery code", challenge);
        Assert.Contains("Confirm sign in", challenge);
        Assert.Equal("/login", (await guest.GetAsync("/posts")).Location());
        Assert.Contains("authentication code is invalid", await (await guest.Submit(Login, Login, new() { ["code"] = "invalid" })).Content.ReadAsStringAsync());
        Assert.Equal("/admin/posts", (await guest.Submit(Login, Login, new() { ["code"] = recovery })).Location());
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync("/admin")).StatusCode);
    }
}
