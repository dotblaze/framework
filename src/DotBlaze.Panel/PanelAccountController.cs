using DotBlaze.Support;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Panel;

public enum PanelAccountPage { Register, Forgot, Reset, Verify, Profile, Message }

public sealed record PanelAccountView(PanelOptions Panel, PanelAccountPage Page, string Name = "", string Email = "",
    string Token = "", string? Error = null, string? Status = null);

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed partial class PanelAccountController(PanelRuntime runtime, AuthOptions auth, IConfiguration config) : BaseController
{
    PanelOptions Panel => runtime.Options(Route.CurrentRouteName()!.Split('.')[1]);
    AuthManager Users => HttpContext.RequestServices.GetRequiredService<AuthManager>();
    string LoginPath => Panel.HasLogin ? Panel.LoginPath : auth.LoginPath;
    string Local(string path) => Url.Content("~" + path);
    IActionResult To(string path) => LocalRedirect(Local(path));
    IActionResult Form(PanelAccountView model) => View("/Views/Panel/Auth/Account.blade.html", model);
    IActionResult GuestForm(PanelAccountView model) => Auth.Check() ? To(Panel.Root) : Form(model);
    IActionResult Invalid(PanelAccountView model, string error)
    {
        Response.StatusCode = 422;
        return Form(model with { Error = error });
    }

    static bool ValidEmail(string email) => email.Length <= 255 && System.Net.Mail.MailAddress.TryCreate(email, out var address)
        && address.Address == email && email.Contains('@');
    static bool ValidPassword(string? password, string? confirmation) =>
        password is { Length: >= 8 and <= 1024 } && !string.IsNullOrWhiteSpace(password) && password == confirmation;
    static string Read(IAuthenticatable user, string field) => (string)user.GetType().GetProperty(field)!.GetValue(user)!;
    static void Write(IAuthenticatable user, string field, object? value) => user.GetType().GetProperty(field)!.SetValue(user, value);
    Task<IAuthenticatable?> ByEmail(string email) => Users.FindUser(new() { ["Email"] = email });
    static void SetPassword(IAuthenticatable user, string password)
    {
        Write(user, "Password", Hash.Make(password));
        if (user.GetType().GetProperty("RememberToken") is not null) user.SetRememberToken(Str.Random(60));
    }

    public IActionResult RegisterForm() => GuestForm(new(Panel, PanelAccountPage.Register));
    public async Task<IActionResult> Register([FromForm] string? name, [FromForm] string? email, [FromForm] string? password, [FromForm] string? passwordConfirmation)
    {
        if (Auth.Check()) return To(Panel.Root);
        var model = new PanelAccountView(Panel, PanelAccountPage.Register, name?.Trim() ?? "", email?.Trim() ?? "");
        if (model.Name.Length is 0 or > 255 || !ValidEmail(model.Email))
            return Invalid(model, "Enter your name and a valid email address.");
        if (!ValidPassword(password, passwordConfirmation))
            return Invalid(model, "Use at least 8 characters and confirm the same password.");
        const string taken = "This email address is already registered.";
        if (await ByEmail(model.Email) is not null) return Invalid(model, taken);
        var user = (IAuthenticatable)Activator.CreateInstance(auth.UserType)!;
        Write(user, "Name", model.Name);
        Write(user, "Email", model.Email);
        Write(user, "Password", Hash.Make(password!));
        try { await ((IModel)user).Save(); }
        catch (DbUpdateException) { if (await ByEmail(model.Email) is not null) return Invalid(model, taken); throw; }
        if (!await Users.Allows(user, Panel.CanAccess))
            return Form(new(Panel, PanelAccountPage.Message, Status: "Your account was created. Access to this panel requires approval."));
        await Auth.Login(user);
        if (Panel.RequiresEmailVerification)
        {
            await SendVerification(user);
            return To(Panel.Root + "/email-verification/prompt");
        }
        return To(Panel.Root);
    }

    public IActionResult Forgot() => GuestForm(new(Panel, PanelAccountPage.Forgot));
    public async Task<IActionResult> SendReset([FromForm] string? email)
    {
        if (Auth.Check()) return To(Panel.Root);
        email = email?.Trim() ?? "";
        if (!ValidEmail(email)) return Invalid(new(Panel, PanelAccountPage.Forgot, Email: email), "Enter a valid email address.");
        await Password.SendResetLink(new { Email = email }, (user, token) =>
        {
            var address = user.GetEmailForPasswordReset();
            return SendLink(address, "Reset password", "Use this link to choose a new password.",
                MailUrl("reset", new { email = address, token }));
        });
        return Form(new(Panel, PanelAccountPage.Forgot, Status: "If an account exists, a password reset link will be sent."));
    }
    public IActionResult ResetForm([FromQuery] string? email, [FromQuery] string? token) =>
        GuestForm(new(Panel, PanelAccountPage.Reset, Email: email ?? "", Token: token ?? ""));
    public async Task<IActionResult> Reset([FromForm] string? email, [FromForm] string? token, [FromForm] string? password, [FromForm] string? passwordConfirmation)
    {
        if (Auth.Check()) return To(Panel.Root);
        var model = new PanelAccountView(Panel, PanelAccountPage.Reset, Email: email?.Trim() ?? "", Token: token ?? "");
        if (!ValidPassword(password, passwordConfirmation)) return Invalid(model, "Use at least 8 characters and confirm the same password.");
        var result = await Password.Reset(new { model.Email, model.Token, Password = password }, async (user, value) =>
        {
            SetPassword(user, value);
            await ((IModel)user).Save();
        });
        return result == PasswordStatus.PasswordReset ? RedirectTo(Local(LoginPath)).With("status", result.Message())
            : Invalid(model, "This password reset link is invalid or has expired.");
    }

    string MailUrl(string action, object values, TimeSpan? lifetime = null)
    {
        var route = $"panel.{Panel.IdValue}.auth.{action}";
        var path = lifetime is { } ttl ? URL.TemporarySignedRoute(route, ttl, values, absolute: false) : URL.Route(route, values, absolute: false);
        return config["app:url"] is { Length: > 0 } origin ? origin.TrimEnd('/') + path : URL.To(path);
    }
    Task SendLink(string address, string action, string message, string link) =>
        Notification.Route("mail", address).Notify(new AccountMail(Panel.Title, action, message, link));

    Task SendVerification(IAuthenticatable user)
    {
        var target = (IMustVerifyEmail)user;
        var ttl = TimeSpan.FromMinutes(config.GetValue("auth:verification:expire", 60));
        return SendLink(target.GetEmailForVerification(), "Verify email address", "Confirm this email address to access the panel.",
            MailUrl("verify", new { id = user.GetAuthIdentifier(), hash = EmailVerification.Hash(target) }, ttl));
    }
    public IActionResult Prompt() => Auth.User<IAuthenticatable>() is IMustVerifyEmail user && user.HasVerifiedEmail()
        ? To(Panel.Root) : Form(new(Panel, PanelAccountPage.Verify));
    public async Task<IActionResult> Resend()
    {
        var user = Auth.User<IAuthenticatable>()!;
        if (((IMustVerifyEmail)user).HasVerifiedEmail()) return To(Panel.Root);
        await SendVerification(user);
        return Form(new(Panel, PanelAccountPage.Verify, Status: "A new verification link has been sent."));
    }
    public async Task<IActionResult> Verify(string id, string hash)
    {
        if (!await EmailVerification.Fulfill(id, hash)) return StatusCode(403);
        var intended = await Session.Pull<string>($"panel.{Panel.IdValue}.intended");
        return Url.IsLocalUrl(intended) ? LocalRedirect(intended!) : To(Panel.Root);
    }
    sealed class AccountMail(string panel, string action, string message, string link) : Notification
    {
        public override string[] Via(object notifiable) => ["mail"];
        public override MailMessage ToMail(object notifiable) => new MailMessage().Subject($"{panel} — {action}").Line(message).Action(action, link);
    }
}
