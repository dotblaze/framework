using Microsoft.AspNetCore.Mvc;

namespace SampleApp.Controllers;

/// <summary>
/// "Log in with GitHub/Google/Microsoft": configure the provider in config/Services.cs (client id and secret), otherwise
/// these routes answer 404. A provider account is linked to a user by the provider's id (social_accounts). Its email is only
/// used on the first login, to find or create the user, and only because Socialite returns verified addresses.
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

        var account = await Models.SocialAccount.Where(a => a.Provider == provider && a.ProviderId == social.Id).First();
        var user = account is null ? null : await Models.User.Find(account.UserId);
        if (user is null)
        {
            if (social.Email is null) return RedirectRoute("login").WithErrors(new { Email = "Your account has no verified email address." });
            user = await Link(provider, social, account ?? new Models.SocialAccount());
        }

        if (user is ITwoFactorAuthenticatable twoFactor && TwoFactor.Enabled(twoFactor))
        {
            await TwoFactor.Challenge(twoFactor, remember: true);
            return RedirectRoute("two-factor.login");
        }
        await Auth.Login(user, remember: true);
        return Intended(Home);
    }

    static async Task<Models.User> Link(string provider, SocialiteUser social, Models.SocialAccount account)
    {
        Models.User user = null!;
        await DB.Transaction(async () =>
        {
            var existing = await Models.User.Where(u => u.Email == social.Email).First();
            user = existing ?? await Models.User.Create(new { Name = social.Name ?? social.Nickname ?? social.Email, social.Email, Password = Str.Random(40) });
            if (user.EmailVerifiedAt is null)
            {
                if (existing is not null) await RevokeAccess(existing);
                user.EmailVerifiedAt = DateTime.UtcNow;   // the provider verified it
                await user.Save();
            }
            account.UserId = user.Id;
            account.Provider = provider;
            account.ProviderId = social.Id;
            await account.Save();
        });
        return user;
    }

    /// <summary>
    /// Anyone can register with someone else's address. Until it is verified, whoever made the account may not be the owner
    /// who logs in now, so drop every other way in: the password (which ends its sessions), remembered devices, API tokens,
    /// two-factor authentication, and linked accounts. The owner can choose a password with "forgot password".
    /// </summary>
    static async Task RevokeAccess(Models.User user)
    {
        user.SetRememberToken(Str.Random(60));
        await user.Update(new { Password = Str.Random(40) });
        if (user is IHasApiTokens tokens) await tokens.Tokens().Delete();
        if (user is ITwoFactorAuthenticatable twoFactor) await TwoFactor.Disable(twoFactor);
        await Models.SocialAccount.Where(a => a.UserId == user.Id).Delete();
    }
}
