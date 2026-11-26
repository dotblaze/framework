using Microsoft.AspNetCore.Mvc;

namespace SampleApp.Controllers;

/// <summary>The second login step for users with two-factor authentication: a code from their app, or a recovery code.</summary>
public class TwoFactorChallengeController : BaseController
{
    const string Home = "/posts";

    public async Task<IActionResult> Show() =>
        await TwoFactor.ChallengedUser() is null ? RedirectRoute("login") : View("auth/TwoFactorChallenge");

    public async Task<IActionResult> Store([FromForm] string? code, [FromForm(Name = "recovery_code")] string? recoveryCode)
    {
        if (await TwoFactor.ChallengedUser() is null) return RedirectRoute("login");
        if (!await TwoFactor.CompleteChallenge(code, recoveryCode))
            return Back().WithErrors(new { Code = "The provided two factor authentication code was invalid." });
        return Intended(Home);
    }
}
