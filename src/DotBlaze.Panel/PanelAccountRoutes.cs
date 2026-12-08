using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;

namespace DotBlaze.Panel;

internal static class PanelAccountRoutes
{
    internal static void Map(PanelOptions panel, string auth, HashSet<string> slugs)
    {
        void Reserve(string slug)
        {
            if (!slugs.Add(slug)) throw new InvalidOperationException($"Panel account route '{slug}' is already in use.");
        }
        Route.Prefix(panel.Root).Name("panel." + panel.IdValue + ".").Group(() =>
        {
            Route.Get<PanelController>("/assets/{asset}", c => c.Asset).Name("asset");
            if (panel.HasRegistration)
            {
                Reserve("register");
                Route.Get<PanelAccountController>("/register", c => c.RegisterForm).Name("auth.register");
                Route.Post<PanelAccountController>("/register", c => c.Register).Middleware("throttle:6,1").Name("auth.register.store");
            }
            if (panel.HasPasswordReset)
            {
                Reserve("password-reset");
                Route.Get<PanelAccountController>("/password-reset/request", c => c.Forgot).Name("auth.forgot");
                Route.Post<PanelAccountController>("/password-reset/request", c => c.SendReset).Middleware("throttle:6,1").Name("auth.forgot.send");
                Route.Get<PanelAccountController>("/password-reset/reset", c => c.ResetForm).Name("auth.reset");
                Route.Post<PanelAccountController>("/password-reset/reset", c => c.Reset).Middleware("throttle:6,1").Name("auth.reset.store");
            }
            if (panel.HasLogin) Route.Post<PanelLoginController>("/logout", c => c.SignOutPanel).Middleware(auth).Name("auth.logout");
            if (panel.RequiresEmailVerification)
            {
                Reserve("email-verification");
                Route.Get<PanelAccountController>("/email-verification/prompt", c => c.Prompt).Middleware(auth).Name("auth.verify.prompt");
                Route.Post<PanelAccountController>("/email-verification/prompt", c => c.Resend).Middleware(auth, "throttle:6,1").Name("auth.verify.resend");
                Route.Get<PanelAccountController>("/email-verification/verify/{id}/{hash}", c => c.Verify).Middleware(auth, "signed").Name("auth.verify");
            }
            if (panel.HasProfile)
            {
                Reserve("profile");
                var middleware = new List<string> { auth };
                if (panel.RequiresEmailVerification) middleware.Add("panel-verified:" + panel.IdValue);
                middleware.AddRange(panel.MiddlewareNames);
                if (panel.HasMultiFactorAuthentication)
                {
                    Route.Middleware(middleware.ToArray()).Group(() =>
                    {
                        Route.Get<PanelMfaController>("/profile/mfa", c => c.Show).Name("auth.mfa");
                        Route.Post<PanelMfaController>("/profile/mfa", c => c.Submit).Middleware("throttle:12,1").Name("auth.mfa.submit");
                    });
                    middleware.Add("panel-mfa:" + panel.IdValue);
                }
                Route.Middleware(middleware.ToArray()).Group(() =>
                {
                    Route.Get<PanelAccountController>("/profile", c => c.ProfileForm).Name("auth.profile");
                    Route.Post<PanelAccountController>("/profile", c => c.UpdateProfile).Middleware("throttle:10,1").Name("auth.profile.save");
                    if (panel.VerifiesEmailChanges)
                        Route.Get<PanelAccountController>("/profile/email/verify/{id}/{token}", c => c.ConfirmChange).Middleware("signed").Name("auth.email.confirm");
                });
                if (panel.VerifiesEmailChanges)
                    Route.Get<PanelAccountController>("/profile/email/cancel/{id}/{token}", c => c.CancelChange).Middleware("signed").Name("auth.email.cancel");
            }
        });
    }
}

internal sealed class VerifiedPanelEmail(PanelRuntime runtime) : IParameterizedRouteMiddleware
{
    public async Task Handle(HttpContext context, Func<Task> next, string[] parameters)
    {
        if (Auth.User<IAuthenticatable>() is IMustVerifyEmail { } user && user.HasVerifiedEmail()) { await next(); return; }
        var panel = runtime.Options(parameters.Single());
        if (!await panel.CanAccess(context)) { context.Response.StatusCode = StatusCodes.Status403Forbidden; return; }
        if (context.Request.WantsJson()) { context.Response.StatusCode = StatusCodes.Status403Forbidden; return; }
        if (HttpMethods.IsGet(context.Request.Method))
            await Session.Put($"panel.{panel.IdValue}.intended", context.Request.GetEncodedPathAndQuery());
        context.Response.Redirect(context.Request.PathBase + panel.Root + "/email-verification/prompt");
    }
}
