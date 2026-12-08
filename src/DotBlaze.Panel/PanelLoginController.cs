using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Panel;

internal sealed class AuthenticatePanel(PanelRuntime runtime) : IParameterizedRouteMiddleware
{
    public async Task Handle(HttpContext context, Func<Task> next, string[] parameters)
    {
        if (Auth.Check()) { await next(); return; }
        if (context.Request.WantsJson()) { context.Response.StatusCode = StatusCodes.Status401Unauthorized; return; }

        var panel = runtime.Options(parameters.Single());
        if (HttpMethods.IsGet(context.Request.Method))
            await Session.Put($"panel.{panel.IdValue}.intended", context.Request.GetEncodedPathAndQuery());
        context.Response.Redirect(context.Request.PathBase + panel.LoginPath);
    }
}

public sealed record PanelLoginView(PanelOptions Panel, bool Challenge = false, string Email = "", bool Remember = false, string? Error = null, bool EmailChallenge = false);

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PanelLoginController(PanelRuntime runtime) : BaseController
{
    const string Failed = "These credentials do not match our records.";
    sealed record Pending(string UserId, string PasswordStamp, bool Remember, DateTimeOffset Expires, bool EmailChallenge);
    PanelOptions Panel => runtime.Options(Route.CurrentRouteName()!.Split('.')[1]);
    string ChallengeKey => $"panel.{Panel.IdValue}.challenge";
    AuthManager Users => HttpContext.RequestServices.GetRequiredService<AuthManager>();
    IActionResult Form(PanelLoginView model) => View(model.Panel.LoginView, model);

    async Task<IActionResult> Home()
    {
        var intended = await Session.Pull<string>($"panel.{Panel.IdValue}.intended");
        return LocalRedirect(Url.IsLocalUrl(intended) ? intended! : Url.Content("~" + Panel.Root));
    }

    async Task<Pending?> PendingChallenge()
    {
        var pending = await Session.Get<Pending>(ChallengeKey);
        if (pending is null || pending.Expires > Date.UtcNow) return pending;
        await Session.Forget(ChallengeKey);
        return null;
    }

    public async Task<IActionResult> Show()
    {
        if (Auth.Check()) return await Home();
        var pending = await PendingChallenge();
        return Form(new(Panel, Challenge: pending is not null, EmailChallenge: pending?.EmailChallenge == true));
    }

    public async Task<IActionResult> SubmitCredentials([FromForm] string? email, [FromForm] string? password, [FromForm] bool remember,
        [FromForm] string? code, [FromForm] bool restart, [FromForm] bool sendEmail)
    {
        if (Auth.Check()) return await Home();
        if (restart)
        {
            await Session.Forget(ChallengeKey);
            return LocalRedirect(Url.Content("~" + Panel.LoginPath));
        }
        if (await PendingChallenge() is { } pending) return await Verify(pending, code, sendEmail);

        email = email?.Trim() ?? "";
        var key = $"login:{email.ToLowerInvariant()}|{HttpContext.Connection.RemoteIpAddress}";
        var model = new PanelLoginView(Panel, Email: email, Remember: remember);
        if (await RateLimiter.Hit(key) > 5) return await Throttled(model, key);
        var user = email.Length > 0 && !string.IsNullOrEmpty(password) ? await Auth.Validate(new { Email = email, Password = password }) : null;
        if (user is null || !await Users.Allows(user, Panel.CanAccess))
            return Form(model with { Error = Failed });
        await RateLimiter.Clear(key);
        var emailFactor = Panel.HasMultiFactorAuthentication && PanelMfa.Email(user);
        if (PanelMfa.App(user) || emailFactor)
        {
            await Session.Regenerate();
            await Session.Put(ChallengeKey, new Pending(user.GetAuthIdentifier().ToString()!, AuthManager.PasswordStamp(user), remember, Date.UtcNow.AddMinutes(5), emailFactor));
            return LocalRedirect(Url.Content("~" + Panel.LoginPath));
        }
        await Auth.Login(user, remember);
        return await Home();
    }

    async Task<IActionResult> Verify(Pending pending, string? code, bool sendEmail)
    {
        if (await Users.FindUserById(pending.UserId) is not { } user ||
            (!PanelMfa.App(user) && !(Panel.HasMultiFactorAuthentication && PanelMfa.Email(user))) || AuthManager.PasswordStamp(user) != pending.PasswordStamp || !await Users.Allows(user, Panel.CanAccess))
        {
            await Session.Forget(ChallengeKey);
            return Form(new(Panel, Error: Failed));
        }
        var key = $"panel.mfa:{pending.UserId}";
        var model = new PanelLoginView(Panel, Challenge: true, EmailChallenge: pending.EmailChallenge);
        if (sendEmail && pending.EmailChallenge && PanelMfa.Email(user))
        {
            var sent = await PanelMfa.Send(Panel, (IPanelEmailMfa)user, "challenge");
            return Form(model with { Error = sent ? "Check your email for a code." : "Please wait before requesting another code." });
        }
        if (await RateLimiter.Hit(key) > 5) return await Throttled(model, key);
        if (string.IsNullOrWhiteSpace(code) || !(Panel.HasMultiFactorAuthentication ? await PanelMfa.Verify(Panel, user, code) :
            user is ITwoFactorAuthenticatable app && (await TwoFactor.VerifyCode(app, code) || await TwoFactor.UseRecoveryCode(app, code))))
            return Form(model with { Error = "The authentication code is invalid." });
        await Session.Forget(ChallengeKey);
        await RateLimiter.Clear(key);
        await Auth.Login(user, pending.Remember);
        if (Panel.HasMultiFactorAuthentication) await PanelMfa.Remember(Panel, user);
        return await Home();
    }

    async Task<IActionResult> Throttled(PanelLoginView model, string key)
    {
        var seconds = await RateLimiter.AvailableIn(key);
        Response.StatusCode = StatusCodes.Status429TooManyRequests;
        Response.Headers.RetryAfter = seconds.ToString();
        return Form(model with { Error = $"Too many attempts. Please try again in {seconds} seconds." });
    }

    public async Task<IActionResult> SignOutPanel()
    {
        await Auth.Logout();
        return LocalRedirect(Url.Content("~" + Panel.LoginPath));
    }
}
