using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Panel;

public sealed record PanelMfaView(PanelOptions Panel, bool AppAvailable, bool EmailAvailable, bool AppEnabled,
    bool EmailEnabled, bool Challenge, bool AppPending, string? Message = null, string? Secret = null,
    IReadOnlyList<string>? RecoveryCodes = null);

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PanelMfaController(PanelRuntime runtime) : BaseController
{
    PanelOptions Panel => runtime.Options(Route.CurrentRouteName()!.Split('.')[1]);

    async Task<IActionResult> Page(IAuthenticatable user, string? message = null, string? secret = null, IReadOnlyList<string>? codes = null)
    {
        var challenge = PanelMfa.Enabled(user) && !await PanelMfa.Satisfied(Panel, user);
        return View("/Views/Panel/Auth/Mfa.blade.html", new PanelMfaView(Panel, user is ITwoFactorAuthenticatable,
            user is IPanelEmailMfa, PanelMfa.App(user), PanelMfa.Email(user), challenge,
            user is ITwoFactorAuthenticatable app && TwoFactor.Pending(app), message, secret, codes));
    }

    public async Task<IActionResult> Show()
    {
        if (Auth.User<IAuthenticatable>() is not { } user || !await Panel.CanAccess(HttpContext)) throw new AuthorizationException();
        return await Page(user);
    }

    public async Task<IActionResult> Submit([FromForm] string operation, [FromForm] string? password, [FromForm] string? code)
    {
        if (Auth.User<IAuthenticatable>() is not { } current || !await Panel.CanAccess(HttpContext)) throw new AuthorizationException();
        var id = current.GetAuthIdentifier().ToString()!;
        if (await RateLimiter.Hit($"panel.mfa.manage:{id}") > 12) return StatusCode(429);
        IActionResult result = StatusCode(403);
        await Cache.Lock("panel.mfa.manage:" + id, TimeSpan.FromSeconds(30)).Block(TimeSpan.FromSeconds(5), async () =>
        {
            var user = await HttpContext.RequestServices.GetRequiredService<AuthManager>().FindUserById(id);
            if (user is not IModel model) return;
            var stamp = AuthManager.PasswordStamp(current);
            await model.Reload();
            if (AuthManager.PasswordStamp(user) != stamp || !await Panel.CanAccess(HttpContext)) return;
            result = await Update(user, operation, password, code?.Trim() ?? "");
        });
        return result;
    }

    async Task<IActionResult> Update(IAuthenticatable user, string operation, string? password, string code)
    {
        if (PanelMfa.Enabled(user) && !await PanelMfa.Satisfied(Panel, user))
        {
            if (operation == "send" && PanelMfa.Email(user))
                return await Send(user, "challenge");
            if (operation != "verify" || !await PanelMfa.Verify(Panel, user, code)) return await Page(user, "Enter a valid authentication or recovery code.");
            await PanelMfa.Remember(Panel, user);
            return LocalRedirect(Url.Content("~" + Panel.Root));
        }

        if (string.IsNullOrEmpty(password) || !Auth.ValidatePassword(password)) return await Page(user, "Your current password is required.");
        if (user is ITwoFactorAuthenticatable app)
        {
            if (operation == "setup-app" && !TwoFactor.Enabled(app))
            {
                await TwoFactor.Enable(app);
                return await Page(user, "Enter this setup key in your authenticator, then confirm its code.", TwoFactor.Secret(app));
            }
            if (operation == "confirm-app" && TwoFactor.Pending(app))
            {
                if (!await TwoFactor.Confirm(app, code)) return await Page(user, "The authentication code is invalid.");
                await PanelMfa.Remember(Panel, user);
                return await Page(user, "Store these recovery codes in a safe place.", codes: TwoFactor.RecoveryCodes(app));
            }
            if (operation == "regenerate" && TwoFactor.Enabled(app))
            {
                await TwoFactor.RegenerateRecoveryCodes(app);
                return await Page(user, "These codes replace all previous recovery codes.", codes: TwoFactor.RecoveryCodes(app));
            }
            if (operation == "disable-app" && TwoFactor.Enabled(app) && (!Panel.RequiresMultiFactorAuthentication || PanelMfa.Email(user)))
            {
                await TwoFactor.Disable(app);
                await PanelMfa.Remember(Panel, user);
                return await Page(user, "Authenticator disabled.");
            }
        }
        if (user is IPanelEmailMfa email)
        {
            if (operation == "setup-email" && !email.PanelEmailMfaEnabled) return await Send(user, "enroll");
            if (operation == "confirm-email" && !email.PanelEmailMfaEnabled)
            {
                if (!await PanelMfa.VerifyEmail(Panel, email, "enroll", code)) return await Page(user, "The email code is invalid or expired.");
                email.PanelEmailMfaEnabled = true;
            }
            else if (operation == "disable-email" && email.PanelEmailMfaEnabled && (!Panel.RequiresMultiFactorAuthentication || PanelMfa.App(user)))
                email.PanelEmailMfaEnabled = false;
            else return await Page(user, "This change is unavailable.");
            await ((IModel)user).SaveQuietly();
            await PanelMfa.Remember(Panel, user);
            return await Page(user, "Email authentication updated.");
        }
        return await Page(user, "This change is unavailable.");
    }

    async Task<IActionResult> Send(IAuthenticatable user, string purpose)
    {
        var sent = await PanelMfa.Send(Panel, (IPanelEmailMfa)user, purpose);
        return await Page(user, sent ? "Check your email for a six-digit code." : "Please wait before requesting another code.");
    }
}
