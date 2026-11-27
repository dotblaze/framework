using SampleApp.Controllers;

namespace SampleApp.Routes;

/// <summary>Authentication routes (login, registration, password reset, email verification), registered by app/Providers/RouteServiceProvider.</summary>
public static class AuthRoutes
{
    public static void Map()
    {
        Route.Middleware("guest").Group(() =>
        {
            Route.Get<AuthController>("/login", c => c.ShowLogin).Name("login");
            Route.Post<AuthController>("/login", c => c.Login);
            Route.Get<AuthController>("/register", c => c.ShowRegister).Name("register");
            Route.Post<AuthController>("/register", c => c.Register);

            Route.Get<PasswordResetController>("/forgot-password", c => c.Forgot).Name("password.request");
            Route.Post<PasswordResetController>("/forgot-password", c => c.SendLink).Name("password.email");
            Route.Get<PasswordResetController>("/reset-password/{token}", c => c.Show).Name("password.reset");
            Route.Post<PasswordResetController>("/reset-password", c => c.Store).Name("password.store");

            Route.Get<TwoFactorChallengeController>("/two-factor-challenge", c => c.Show).Name("two-factor.login");
            Route.Post<TwoFactorChallengeController>("/two-factor-challenge", c => c.Store).Middleware("throttle:5,1");

            // "Log in with GitHub/Google/Microsoft" (configure config/Services.cs first).
            Route.Get<SocialiteController>("/auth/{provider}/redirect", c => c.ToProvider).Name("socialite.redirect");
            Route.Get<SocialiteController>("/auth/{provider}/callback", c => c.Callback).Name("socialite.callback");
        });

        Route.Middleware("auth").Group(() =>
        {
            Route.Get<EmailVerificationController>("/verify-email", c => c.Notice).Name("verification.notice");
            Route.Get<EmailVerificationController>("/verify-email/{id}/{hash}", c => c.Verify).Name("verification.verify").Middleware("signed", "throttle:6,1");
            Route.Post<EmailVerificationController>("/email/verification-notification", c => c.Send).Name("verification.send").Middleware("throttle:6,1");

            Route.Get<ConfirmablePasswordController>("/confirm-password", c => c.Show).Name("password.confirm");
            Route.Post<ConfirmablePasswordController>("/confirm-password", c => c.Store).Middleware("throttle:6,1");

            Route.Post<AuthController>("/logout", c => c.Logout).Name("logout");
        });
    }
}
