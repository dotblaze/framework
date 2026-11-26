using System.Text.RegularExpressions;
using DotBlaze;
using DotBlaze.Testing;
using SampleApp.Models;

namespace SampleApp.Tests;

/// <summary>API tokens, two-factor authentication, and social login in the sample app.</summary>
[Collection("app")]
public class ApiTokenTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Tokens_authenticate_api_requests_with_abilities()
    {
        var user = await app.Run(() => User.Factory().Create());

        (await app.Client().PostJson("/api/tokens", new { email = user.Email, password = "wrong", deviceName = "phone" }))
            .AssertUnprocessable().AssertJsonValidationErrors("email");

        var issued = (await app.Client().PostJson("/api/tokens", new { email = user.Email, password = "password", deviceName = "phone", abilities = new[] { "posts:read" } }))
            .AssertOk().AssertJsonPath("abilities", new[] { "posts:read" });
        var readOnly = issued.Json()!["token"]!.GetValue<string>();
        Assert.Matches(@"^\d+\|\w{40}$", readOnly);

        (await app.Client().WithHeader("Authorization", "Bearer " + readOnly).GetJson("/api/user")).AssertOk().AssertJsonPath("email", user.Email);
        (await app.Client().GetJson("/api/user")).AssertUnauthorized();
        (await app.Client().WithHeader("Authorization", "Bearer 1|not-a-token").GetJson("/api/user")).AssertUnauthorized();

        // The ability middleware: this token cannot create posts, a token with the ability can.
        (await app.Client().WithHeader("Authorization", "Bearer " + readOnly).PostJson("/api/posts", new { title = "T", body = "B" }))
            .AssertForbidden().AssertJson(new { message = "Invalid ability provided." });
        var writer = await app.Run(async () => (await user.CreateToken("writer", ["posts:create"])).PlainTextToken);
        (await app.Client().WithHeader("Authorization", "Bearer " + writer).PostJson("/api/posts", new { title = "From a token", body = "B" }))
            .AssertCreated().AssertJsonPath("title", "From a token");
        await app.AssertDatabaseHas("posts", new { title = "From a token", user_id = user.Id });

        // Revoking the current token, and expired tokens.
        (await app.Client().WithHeader("Authorization", "Bearer " + readOnly).DeleteJson("/api/tokens/current")).AssertNoContent();
        (await app.Client().WithHeader("Authorization", "Bearer " + readOnly).GetJson("/api/user")).AssertUnauthorized();
        var expired = await app.Run(async () => (await user.CreateToken("old", expiresAt: DateTime.UtcNow.AddMinutes(-1))).PlainTextToken);
        (await app.Client().WithHeader("Authorization", "Bearer " + expired).GetJson("/api/user")).AssertUnauthorized();
        Assert.Equal(2, await app.Run(() => user.Tokens().Count()));
    }
}

[Collection("app")]
public class TwoFactorTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Turning_on_two_factor_then_logging_in_with_a_code()
    {
        var user = await app.Run(() => User.Factory().Create());
        var client = app.Client().ActingAs(user);
        await client.Post("/confirm-password", new { password = "password" });

        (await client.Post("/settings/two-factor")).AssertRedirect("/settings");
        var settings = (await client.Get("/settings")).AssertOk();
        var secret = Regex.Match(settings.Body, "data-secret>([A-Z2-7]+)<").Groups[1].Value;
        Assert.Equal(32, secret.Length);

        (await client.Post("/settings/two-factor/confirm", new { code = "000000" })).AssertSessionHasErrors("Code");
        (await client.Post("/settings/two-factor/confirm", new { code = Totp.Code(secret, DateTimeOffset.UtcNow) }))
            .AssertSessionHas("status", "Two-factor authentication is now on.");
        var codes = Regex.Matches((await client.Get("/settings")).AssertOk().Body, @"<li>(\w{10}-\w{10})</li>").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(8, codes.Count);

        // Logging in now asks for a code; the password alone does not log in.
        var browser = app.Client();
        (await browser.Post("/login", new { Email = user.Email, Password = "password" })).AssertRedirect("/two-factor-challenge");
        (await browser.Get("/posts")).AssertRedirect("/login");
        (await browser.Get("/two-factor-challenge")).AssertOk().AssertSee("Two-factor authentication");
        (await browser.Post("/two-factor-challenge", new { code = "123456" })).AssertSessionHasErrors("Code");
        (await browser.Post("/two-factor-challenge", new { recovery_code = codes[0] })).AssertRedirect("/posts");
        (await browser.Get("/posts")).AssertOk();

        // The recovery code was replaced; it cannot be used twice.
        var after = Regex.Matches((await client.Get("/settings")).Body, @"<li>(\w{10}-\w{10})</li>").Select(m => m.Groups[1].Value).ToList();
        Assert.DoesNotContain(codes[0], after);
        Assert.Equal(codes.Skip(1), after.Skip(1));

        (await client.Delete("/settings/two-factor")).AssertSessionHas("status", "Two-factor authentication is now off.");
        (await app.Client().Post("/login", new { Email = user.Email, Password = "password" })).AssertRedirect("/posts");
        (await app.Client().Get("/two-factor-challenge")).AssertRedirect("/login");
    }

    [Fact]
    public async Task A_code_is_accepted_only_once()
    {
        var user = await app.Run(async () =>
        {
            var u = await User.Factory().Create();
            await TwoFactor.Enable(u);
            return u;
        });
        await app.Run(async () =>
        {
            var code = Totp.Code(TwoFactor.Secret(user), DateTimeOffset.UtcNow);
            Assert.True(await TwoFactor.VerifyCode(user, code));
            Assert.False(await TwoFactor.VerifyCode(user, code));   // replayed
            Assert.StartsWith("otpauth://totp/SampleApp%3A", TwoFactor.QrCodeUrl(user));
        });
    }
}

/// <summary>GitHub login configured (with fake credentials; the HTTP calls are faked).</summary>
public sealed class SocialBlogApp : BlogApp
{
    protected override void Settings(IDictionary<string, string?> settings)
    {
        base.Settings(settings);
        settings["services:github:client_id"] = "client";
        settings["services:github:client_secret"] = "secret";
        settings["services:github:redirect"] = "/auth/github/callback";
    }
}

[Collection("app")]
public class SocialiteTest(SocialBlogApp app) : IClassFixture<SocialBlogApp>
{
    [Fact]
    public async Task Logging_in_with_github_creates_a_verified_user()
    {
        var http = Http.Fake(new()
        {
            ["github.com/login/oauth/access_token"] = Http.Response(new { access_token = "gho_token", token_type = "bearer" }),
            ["api.github.com/user"] = Http.Response(new { id = 42, login = "octocat", name = "The Octocat", email = "octo@example.com", avatar_url = "https://example.com/a.png" }),
        });
        var browser = app.Client();
        (await browser.Get("/login")).AssertSee("Log in with GitHub").AssertDontSee("Log in with Google");

        var redirect = (await browser.Get("/auth/github/redirect")).AssertRedirectContains("https://github.com/login/oauth/authorize?client_id=client");
        Assert.Contains("redirect_uri=http%3A%2F%2Flocalhost%2Fauth%2Fgithub%2Fcallback", redirect.Location);
        var state = Regex.Match(redirect.Location!, "state=([^&]+)").Groups[1].Value;

        (await browser.Get($"/auth/github/callback?code=abc&state=forged")).AssertRedirect("/login").AssertSessionHasErrors("Email");
        redirect = await browser.Get("/auth/github/redirect");
        state = Regex.Match(redirect.Location!, "state=([^&]+)").Groups[1].Value;
        (await browser.Get($"/auth/github/callback?code=abc&state={state}")).AssertRedirect("/posts");
        (await browser.Get("/posts")).AssertOk();

        http.AssertSent(r => r.Url.Contains("access_token") && r.Body.Contains("code=abc"));
        http.AssertSent(r => r.Url == "https://api.github.com/user" && r.Headers["Authorization"] == "Bearer gho_token");
        var user = await app.Run(() => User.Where(u => u.Email == "octo@example.com").FirstOrFail());
        Assert.Equal("The Octocat", user.Name);
        Assert.NotNull(user.EmailVerifiedAt);

        (await app.Client().Get("/auth/google/redirect")).AssertNotFound();   // not configured
    }
}
