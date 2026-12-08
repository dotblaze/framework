using DotBlaze.Support;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DotBlaze.Panel;

public sealed partial class PanelAccountController
{
    sealed record EmailChange(string PanelId, string Token, string From, string To, string PasswordStamp);
    static string ChangeKey(string id) => "panel.email-change:" + id;
    static CacheLock ChangeLock(string key) => Cache.Lock(key + ":lock", TimeSpan.FromSeconds(30));

    async Task<IAuthenticatable> ProfileUser()
    {
        if (Auth.User<IAuthenticatable>() is not { } user || !await Panel.CanAccess(HttpContext)) throw new AuthorizationException();
        return user;
    }
    public async Task<IActionResult> ProfileForm()
    {
        var user = await ProfileUser();
        return Form(new(Panel, PanelAccountPage.Profile, Read(user, "Name"), Read(user, "Email")));
    }
    public async Task<IActionResult> UpdateProfile([FromForm] string? name, [FromForm] string? email,
        [FromForm] string? currentPassword, [FromForm] string? password, [FromForm] string? passwordConfirmation)
    {
        var user = await ProfileUser();
        var model = new PanelAccountView(Panel, PanelAccountPage.Profile, name?.Trim() ?? "", email?.Trim() ?? "");
        if (model.Name.Length is 0 or > 255 || !ValidEmail(model.Email)) return Invalid(model, "Enter your name and a valid email address.");
        var oldEmail = Read(user, "Email");
        var changeEmail = !string.Equals(oldEmail, model.Email, StringComparison.OrdinalIgnoreCase);
        var changePassword = !string.IsNullOrEmpty(password) || !string.IsNullOrEmpty(passwordConfirmation);
        if ((changeEmail || changePassword) && (string.IsNullOrEmpty(currentPassword) || !Auth.ValidatePassword(currentPassword)))
            return Invalid(model, "Your current password is incorrect.");
        if (changePassword && !ValidPassword(password, passwordConfirmation))
            return Invalid(model, "Use at least 8 characters and confirm the same password.");
        if (changeEmail && await ByEmail(model.Email) is not null) return Invalid(model, "This email address is already registered.");
        Write(user, "Name", model.Name);
        if (changePassword) SetPassword(user, password!);
        if (changeEmail && !Panel.VerifiesEmailChanges)
        {
            Write(user, "Email", model.Email);
            if (user is IMustVerifyEmail) Write(user, "EmailVerifiedAt", null);
        }
        try { await ((IModel)user).Save(); }
        catch (DbUpdateException) { if (changeEmail && await ByEmail(model.Email) is not null) return Invalid(model, "This email address is already registered."); throw; }
        if (changePassword) await Auth.Login(user);
        if (changeEmail && Panel.VerifiesEmailChanges)
        {
            await RequestEmailChange(user, oldEmail, model.Email);
            return Form(model with { Email = oldEmail, Status = "Check your new email address to confirm the change." });
        }
        if (changeEmail && Panel.RequiresEmailVerification)
        {
            await SendVerification(user);
            return To(Panel.Root + "/email-verification/prompt");
        }
        return Form(model with { Status = "Your profile has been saved." });
    }

    async Task RequestEmailChange(IAuthenticatable user, string from, string to)
    {
        var id = user.GetAuthIdentifier().ToString()!;
        var token = Str.Random(64);
        var ttl = TimeSpan.FromHours(1);
        var key = ChangeKey(id);
        var change = new EmailChange(Panel.IdValue, token, from, to, AuthManager.PasswordStamp(user));
        await ChangeLock(key).Block(TimeSpan.FromSeconds(5), () => Cache.Put(key, change, ttl));
        // Send the cancellation link first. A failed notification to the owner must not release the confirmation link.
        await SendLink(from, "Cancel email change", "An email address change was requested. Cancel it if you did not request it.",
            MailUrl("email.cancel", new { id, token }, ttl));
        await SendLink(to, "Confirm email change", "Confirm this address to use it for your account.",
            MailUrl("email.confirm", new { id, token }, ttl));
    }

    public async Task<IActionResult> ConfirmChange(string id, string token)
    {
        var user = await ProfileUser();
        if (user.GetAuthIdentifier().ToString() != id) return StatusCode(403);
        var key = ChangeKey(id);
        IActionResult result = StatusCode(403);
        await ChangeLock(key).Block(TimeSpan.FromSeconds(5), async () =>
        {
            var change = await Cache.Get<EmailChange>(key);
            if (change is null || change.PanelId != Panel.IdValue || change.Token != token ||
                change.From != Read(user, "Email") || change.PasswordStamp != AuthManager.PasswordStamp(user)) return;
            if (await ByEmail(change.To) is not null)
            {
                result = Invalid(new(Panel, PanelAccountPage.Message), "This email address is already registered.");
                return;
            }
            Write(user, "Email", change.To);
            try
            {
                if (user is IMustVerifyEmail verified) await verified.MarkEmailAsVerified();
                else await ((IModel)user).Save();
            }
            catch (DbUpdateException) { if (await ByEmail(change.To) is null) throw; result = StatusCode(409); return; }
            await Cache.Forget(key);
            result = Form(new(Panel, PanelAccountPage.Profile, Read(user, "Name"), change.To, Status: "Your email address has been updated."));
        });
        return result;
    }
    public async Task<IActionResult> CancelChange(string id, string token)
    {
        var key = ChangeKey(id);
        var cancelled = false;
        await ChangeLock(key).Block(TimeSpan.FromSeconds(5), async () =>
        {
            if (await Cache.Get<EmailChange>(key) is not { } change || change.PanelId != Panel.IdValue || change.Token != token) return;
            cancelled = await Cache.Forget(key);
        });
        return cancelled ? Form(new(Panel, PanelAccountPage.Message, Status: "The email address change was cancelled.")) : StatusCode(403);
    }
}
