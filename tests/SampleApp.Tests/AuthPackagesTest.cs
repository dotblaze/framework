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

/// <summary>GitHub and Microsoft login configured (with fake credentials; the HTTP calls are faked).</summary>
public sealed class SocialBlogApp : BlogApp
{
    protected override void Settings(IDictionary<string, string?> settings)
    {
        base.Settings(settings);
        settings["services:github:client_id"] = "client";
        settings["services:github:client_secret"] = "secret";
        settings["services:github:redirect"] = "/auth/github/callback";
        settings["services:microsoft:client_id"] = "ms-client";
        settings["services:microsoft:client_secret"] = "ms-secret";
        settings["services:microsoft:redirect"] = "/auth/microsoft/callback";
        settings["services:microsoft:tenant"] = "common";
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

    [Fact]
    public async Task Logging_in_with_microsoft_checks_state_and_creates_a_user()
    {
        var http = Http.Fake(new()
        {
            ["login.microsoftonline.com/common/oauth2/v2.0/token"] = Http.Response(new { access_token = "ms_token", id_token = IdToken("microsoft@example.com", verified: true) }),
            ["graph.microsoft.com/v1.0/me"] = Http.Response(new { id = "microsoft-user-id", displayName = "Microsoft User", mail = "microsoft@example.com", userPrincipalName = "other@example.com" }),
        });
        var browser = app.Client();
        (await browser.Get("/login")).AssertSee("Log in with Microsoft").AssertSee("/auth/microsoft/redirect");

        var redirect = (await browser.Get("/auth/microsoft/redirect"))
            .AssertRedirectContains("https://login.microsoftonline.com/common/oauth2/v2.0/authorize?client_id=ms-client");
        Assert.Contains("redirect_uri=http%3A%2F%2Flocalhost%2Fauth%2Fmicrosoft%2Fcallback", redirect.Location);
        Assert.Equal("openid email User.Read", Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(redirect.Location!).Query)["scope"].ToString());

        (await browser.Get("/auth/microsoft/callback?code=abc&state=forged")).AssertRedirect("/login").AssertSessionHasErrors("Email");
        http.AssertSentCount(0);
        redirect = await browser.Get("/auth/microsoft/redirect");
        var state = Regex.Match(redirect.Location!, "state=([^&]+)").Groups[1].Value;
        Assert.NotEmpty(state);
        (await browser.Get($"/auth/microsoft/callback?code=abc&state={state}")).AssertRedirect("/posts");
        (await browser.Get("/posts")).AssertOk();

        var user = await app.Run(() => User.Where(u => u.Email == "microsoft@example.com").FirstOrFail());
        Assert.Equal("Microsoft User", user.Name);
        http.AssertSent(r => r.Url.EndsWith("/oauth2/v2.0/token") && r.Body.Contains("client_secret=ms-secret") && r.Body.Contains("code=abc"));
        http.AssertSent(r => r.Url == "https://graph.microsoft.com/v1.0/me" && r.Headers["Authorization"] == "Bearer ms_token");
    }

    [Fact]
    public async Task Microsoft_login_without_an_email_is_rejected()
    {
        Http.Fake(new()
        {
            ["login.microsoftonline.com/common/oauth2/v2.0/token"] = Http.Response(new { access_token = "ms_token" }),
            ["graph.microsoft.com/v1.0/me"] = Http.Response(new { id = "no-email", displayName = "No Email" }),
        });
        var browser = app.Client();
        var redirect = await browser.Get("/auth/microsoft/redirect");
        var state = Regex.Match(redirect.Location!, "state=([^&]+)").Groups[1].Value;

        (await browser.Get($"/auth/microsoft/callback?code=abc&state={state}")).AssertRedirect("/login").AssertSessionHasErrors("Email");
        (await browser.Get("/posts")).AssertRedirect("/login");
        await app.AssertDatabaseMissing("users", new { name = "No Email" });
    }

    static string IdToken(string email, bool verified) => "e30." + Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(
        System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { tid = "11111111-2222-3333-4444-555555555555", email, xms_edov = verified })) + ".signature";

    static void FakeGitHub(int id, string? email) => Http.Fake(new()
    {
        ["github.com/login/oauth/access_token"] = Http.Response(new { access_token = "gho_token" }),
        ["api.github.com/user"] = Http.Response(new { id, login = "someone", name = "Someone", email }),
        ["api.github.com/user/emails"] = Http.Response(Array.Empty<object>()),
    });

    static async Task<TestResponse> LogIn(TestClient browser, string provider)
    {
        var redirect = await browser.Get($"/auth/{provider}/redirect");
        var state = Regex.Match(redirect.Location!, "state=([^&]+)").Groups[1].Value;
        return await browser.Get($"/auth/{provider}/callback?code=abc&state={state}");
    }

    [Fact]
    public async Task Another_tenants_microsoft_user_cannot_take_over_an_account_with_its_email()
    {
        var victim = await app.Run(() => User.Factory().Create());
        Http.Fake(new()
        {
            ["login.microsoftonline.com/common/oauth2/v2.0/token"] = Http.Response(new { access_token = "ms_token", id_token = IdToken(victim.Email, verified: false) }),
            ["graph.microsoft.com/v1.0/me"] = Http.Response(new { id = "attacker", displayName = "Attacker", mail = victim.Email, userPrincipalName = victim.Email }),
        });
        var browser = app.Client();
        (await LogIn(browser, "microsoft")).AssertRedirect("/login").AssertSessionHasErrors("Email");
        (await browser.Get("/posts")).AssertRedirect("/login");
        await app.AssertDatabaseMissing("social_accounts", new { user_id = victim.Id });
    }

    [Fact]
    public async Task A_provider_account_is_recognized_by_its_id_whatever_its_email()
    {
        FakeGitHub(7001, "first@example.com");
        (await LogIn(app.Client(), "github")).AssertRedirect("/posts");
        var user = await app.Run(() => User.Where(u => u.Email == "first@example.com").FirstOrFail());
        await app.AssertDatabaseHas("social_accounts", new { user_id = user.Id, provider = "github", provider_id = "7001" });

        // The address at the provider changed to someone else's, then disappeared: still the same user.
        var other = await app.Run(() => User.Factory().Create());
        foreach (var email in new[] { other.Email, null })
        {
            FakeGitHub(7001, email);
            var browser = app.Client();
            (await LogIn(browser, "github")).AssertRedirect("/posts");
            (await browser.GetJson("/api/user")).AssertOk().AssertJsonPath("id", user.Id);
        }
        await app.AssertDatabaseMissing("social_accounts", new { user_id = other.Id });
    }

    [Fact]
    public async Task A_verified_user_keeps_their_password_when_a_provider_is_linked()
    {
        var user = await app.Run(() => User.Factory().Create());
        Assert.NotNull(user.EmailVerifiedAt);
        FakeGitHub(7002, user.Email);
        (await LogIn(app.Client(), "github")).AssertRedirect("/posts");
        await app.AssertDatabaseHas("social_accounts", new { user_id = user.Id, provider_id = "7002" });
        Assert.Equal(user.Password, (await app.Run(() => User.FindOrFail(user.Id))).Password);
    }

    // Someone registers with the victim's address and waits for the victim to log in with a provider.
    [Fact]
    public async Task Linking_an_unverified_account_removes_every_way_in_its_creator_had()
    {
        var user = await app.Run(async () =>
        {
            var u = await User.Factory().Create();
            u.EmailVerifiedAt = null;
            await u.Save();
            await TwoFactor.Enable(u);
            u.TwoFactorConfirmedAt = DateTime.UtcNow;
            await u.Save();
            await new SocialAccount { UserId = u.Id, Provider = "github", ProviderId = "attacker" }.Save();
            return u;
        });
        var token = await app.Run(async () => (await user.CreateToken("attacker")).PlainTextToken);
        var attacker = app.Client().ActingAs(user);
        (await attacker.GetJson("/api/user")).AssertOk();

        FakeGitHub(7003, user.Email);
        var victim = app.Client();
        (await LogIn(victim, "github")).AssertRedirect("/posts");
        (await victim.GetJson("/api/user")).AssertOk().AssertJsonPath("id", user.Id);

        (await attacker.GetJson("/api/user")).AssertUnauthorized();
        (await app.Client().WithHeader("Authorization", "Bearer " + token).GetJson("/api/user")).AssertUnauthorized();
        await app.Run(async () =>
        {
            var now = await User.FindOrFail(user.Id);
            Assert.NotNull(now.EmailVerifiedAt);
            Assert.False(Hash.Check("password", now.Password));
            Assert.NotEqual(user.RememberToken, now.RememberToken);
            Assert.False(TwoFactor.Enabled(now));
            Assert.Equal("7003", (await SocialAccount.Where(a => a.UserId == user.Id).Get()).Single().ProviderId);
        });
    }
}
