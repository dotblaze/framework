using System.Net;
using System.Text.RegularExpressions;
using DotBlaze;
using DotBlaze.Panel;
using Microsoft.Extensions.DependencyInjection;

namespace SampleApp.Tests;

[Collection("app")]
public class PanelMfaTest(BlogApp app) : IClassFixture<BlogApp>
{
    const string Settings = "/admin/profile/mfa", Login = "/admin/login", Password = "password123";

    static Task<HttpResponseMessage> Manage(HttpClient client, string operation, string code = "", string password = Password) =>
        client.Submit(Settings, Settings, new() { ["operation"] = operation, ["code"] = code, ["password"] = password });

    string MailCode(string email)
    {
        var match = Regex.Match(app.LastMailTo(email).TextBody ?? "", @"verification code is (\d{6})");
        Assert.True(match.Success);
        return match.Groups[1].Value;
    }

    [Fact]
    public async Task Required_email_enrollment_and_sign_in_use_distinct_single_use_challenges()
    {
        const string email = "panel-mfa-email@example.test";
        var panel = (DotBlaze.Panel.Panel)app.Services.GetServices<PanelOptions>().Single(p => p.IdValue == "admin");
        panel.MultiFactorAuthentication(required: true);
        try
        {
            using var account = await app.SignUp(email);
            using var existingSession = app.Browser();
            await existingSession.Submit(Login, Login, new() { ["email"] = email, ["password"] = Password });
            Assert.Equal(Settings, (await account.GetAsync("/admin")).Location());
            Assert.Equal(Settings, (await account.GetAsync("/admin/profile")).Location());
            Assert.Contains("current password is required", await (await Manage(account, "setup-email", password: "wrong")).Content.ReadAsStringAsync());
            await Manage(account, "setup-email");
            var enrollment = MailCode(email);
            Assert.Contains("updated", await (await Manage(account, "confirm-email", enrollment)).Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.OK, (await account.GetAsync("/admin")).StatusCode);
            Assert.Equal(Settings, (await existingSession.GetAsync("/admin")).Location());
            Assert.Contains("authentication or recovery code", (await existingSession.GetStringAsync(Settings)).ToLowerInvariant());
            Assert.Contains("unavailable", await (await Manage(account, "disable-email")).Content.ReadAsStringAsync());

            using var guest = app.Browser();
            Assert.Equal(Login, (await guest.Submit(Login, Login, new() { ["email"] = email, ["password"] = Password })).Location());
            Assert.Contains("Email me a code", await guest.GetStringAsync(Login));
            Assert.Contains("invalid", await (await guest.Submit(Login, Login, new() { ["code"] = enrollment })).Content.ReadAsStringAsync());
            await guest.Submit(Login, Login, new() { ["sendEmail"] = "true" });
            var code = MailCode(email);
            Assert.Equal("/admin", (await guest.Submit(Login, Login, new() { ["code"] = code })).Location());
            Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync("/admin")).StatusCode);
            await guest.Submit("/admin", "/admin/logout", []);
            await guest.Submit(Login, Login, new() { ["email"] = email, ["password"] = Password });
            Assert.Contains("invalid", await (await guest.Submit(Login, Login, new() { ["code"] = code })).Content.ReadAsStringAsync());
        }
        finally { panel.MultiFactorAuthentication(); }
    }

    [Fact]
    public async Task Authenticator_setup_confirmation_and_recovery_rotation_from_profile()
    {
        const string email = "panel-mfa-app@example.test";
        using var account = await app.SignUp(email);
        Assert.Contains(Settings, await account.GetStringAsync("/admin/profile"));
        var setup = await (await Manage(account, "setup-app")).Content.ReadAsStringAsync();
        var secret = Regex.Match(setup, @"setup key <code>([A-Z2-7]+)</code>").Groups[1].Value;
        Assert.NotEmpty(secret);
        var confirmed = await (await Manage(account, "confirm-app", Totp.Code(secret, Date.UtcNow))).Content.ReadAsStringAsync();
        var codes = Regex.Matches(confirmed, @"<li><code>([^<]+)</code></li>");
        Assert.Equal(8, codes.Count);
        var rotated = await (await Manage(account, "regenerate")).Content.ReadAsStringAsync();
        var replacement = Regex.Match(rotated, @"<li><code>([^<]+)</code></li>").Groups[1].Value;
        Assert.NotEmpty(replacement);
        using var guest = app.Browser();
        await guest.Submit(Login, Login, new() { ["email"] = email, ["password"] = Password });
        Assert.Contains("invalid", await (await guest.Submit(Login, Login, new() { ["code"] = codes[0].Groups[1].Value })).Content.ReadAsStringAsync());
        Assert.Equal("/admin", (await guest.Submit(Login, Login, new() { ["code"] = replacement })).Location());
        Assert.Contains("Authenticator disabled", await (await Manage(guest, "disable-app")).Content.ReadAsStringAsync());
    }
}
