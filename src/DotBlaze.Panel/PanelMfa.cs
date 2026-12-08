using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace DotBlaze.Panel;

public interface IPanelEmailMfa : IAuthenticatable
{
    string Email { get; }
    bool PanelEmailMfaEnabled { get; set; }
}

internal static class PanelMfa
{
    internal static bool App(IAuthenticatable user) => user is ITwoFactorAuthenticatable app && TwoFactor.Enabled(app);
    internal static bool Email(IAuthenticatable user) => user is IPanelEmailMfa { PanelEmailMfaEnabled: true };
    internal static bool Enabled(IAuthenticatable user) => App(user) || Email(user);

    // Bind proof to the account and enrolled factors so changing either invalidates other sessions.
    static string Stamp(IAuthenticatable user) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"{user.GetAuthIdentifier()}|{AuthManager.PasswordStamp(user)}|{(App(user) ? ((ITwoFactorAuthenticatable)user).TwoFactorSecret : "")}|{(Email(user) ? ((IPanelEmailMfa)user).Email : "")}")));

    internal static async Task<bool> Satisfied(PanelOptions panel, IAuthenticatable user) =>
        await Session.Get<string>($"panel.{panel.IdValue}.mfa") == Stamp(user);

    internal static Task Remember(PanelOptions panel, IAuthenticatable user) =>
        Session.Put($"panel.{panel.IdValue}.mfa", Stamp(user));

    static async Task<string> CodeKey(PanelOptions panel, IPanelEmailMfa user, string purpose) =>
        $"panel.otp:{panel.IdValue}:{await Session.Id()}:{Stamp(user)}:{user.Email}:{purpose}";

    internal static async Task<bool> Send(PanelOptions panel, IPanelEmailMfa user, string purpose)
    {
        if (await RateLimiter.Hit($"panel.otp.send:{user.GetAuthIdentifier()}") > 3) return false;
        var code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        var key = await CodeKey(panel, user, purpose);
        await Cache.Put(key, Crypt.Encrypt(code), TimeSpan.FromMinutes(5));
        await Notification.Route("mail", user.Email).Notify(new CodeMail(panel.Title, code));
        return true;
    }

    sealed class CodeMail(string title, string code) : Notification
    {
        public override string[] Via(object notifiable) => ["mail"];
        public override MailMessage ToMail(object notifiable) => new MailMessage().Subject($"{title} sign-in code")
            .Line($"Your verification code is {code}. It expires in five minutes.");
    }

    internal static async Task<bool> VerifyEmail(PanelOptions panel, IPanelEmailMfa user, string purpose, string code)
    {
        if (code.Length != 6 || !code.All(char.IsAsciiDigit)) return false;
        var key = await CodeKey(panel, user, purpose);
        bool valid = false;
        await Cache.Lock(key + ":lock", TimeSpan.FromSeconds(15)).Block(TimeSpan.FromSeconds(3), async () =>
        {
            if (await Cache.Get<string>(key) is not { } encrypted ||
                !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(code), Encoding.ASCII.GetBytes(Crypt.Decrypt<string>(encrypted)!))) return;
            valid = await Cache.Forget(key);
        });
        return valid;
    }

    internal static async Task<bool> Verify(PanelOptions panel, IAuthenticatable user, string code)
    {
        if (App(user) && user is ITwoFactorAuthenticatable app &&
            (await TwoFactor.VerifyCode(app, code) || await TwoFactor.UseRecoveryCode(app, code))) return true;
        return Email(user) && await VerifyEmail(panel, (IPanelEmailMfa)user, "challenge", code);
    }
}

internal sealed class RequirePanelMfa(PanelRuntime runtime) : IParameterizedRouteMiddleware
{
    public async Task Handle(HttpContext context, Func<Task> next, string[] parameters)
    {
        var panel = runtime.Options(parameters.Single());
        var user = Auth.User<IAuthenticatable>();
        if (user is null) { context.Response.StatusCode = 401; return; }
        if (PanelMfa.Enabled(user) ? await PanelMfa.Satisfied(panel, user) : !panel.RequiresMultiFactorAuthentication)
        { await next(); return; }
        if (context.Request.WantsJson()) { context.Response.StatusCode = 403; return; }
        context.Response.Redirect(context.Request.PathBase + panel.Root + "/profile/mfa");
    }
}
