using Microsoft.AspNetCore.Mvc;

namespace SampleApp.Controllers;

/// <summary>
/// "Log in with GitHub/Google/Microsoft": configure the provider in config/Services.cs (client id and secret), otherwise
/// these routes answer 404. A new user is created on the first login, matched by email afterwards.
/// </summary>
public class SocialiteController : BaseController
{
    const string Home = "/posts";
    static readonly string[] Providers = ["github", "google", "microsoft"];

    static bool Available(string provider) => Providers.Contains(provider) && Socialite.Configured(provider);

    public async Task<IActionResult> ToProvider(string provider) =>
        Available(provider) ? await Socialite.Driver(provider).Redirect() : NotFound();

    public async Task<IActionResult> Callback(string provider)
    {
        if (!Available(provider)) return NotFound();
        SocialiteUser social;
        try { social = await Socialite.Driver(provider).User(); }
        catch (Exception e) when (e is InvalidStateException or InvalidOperationException or HttpRequestException)
        {
            return RedirectRoute("login").WithErrors(new { Email = "The login did not work. Please try again." });
        }
        if (social.Email is null) return RedirectRoute("login").WithErrors(new { Email = "Your account has no verified email address." });

        var user = await Models.User.Where(u => u.Email == social.Email).First()
                   ?? await Models.User.Create(new { Name = social.Name ?? social.Nickname ?? social.Email, social.Email, Password = Str.Random(40) });
        if (user.EmailVerifiedAt is null)
        {
            user.EmailVerifiedAt = DateTime.UtcNow;   // the provider verified it
            await user.Save();
        }

        if (user is ITwoFactorAuthenticatable twoFactor && TwoFactor.Enabled(twoFactor))
        {
            await TwoFactor.Challenge(twoFactor, remember: true);
            return RedirectRoute("two-factor.login");
        }
        await Auth.Login(user, remember: true);
        return Intended(Home);
    }
}
