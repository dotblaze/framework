using Microsoft.AspNetCore.Mvc;
using SampleApp.Models;

namespace SampleApp.Controllers;

/// <summary>Email verification: the "verify your email" page, the signed link from the email, and resending it.</summary>
public class EmailVerificationController : BaseController
{
    const string Home = "/posts";

    public IActionResult Notice() => Auth.User<User>()!.HasVerifiedEmail() ? RedirectTo(Home) : View("auth/VerifyEmail");

    public async Task<IActionResult> Verify(string id, string hash) =>
        await EmailVerification.Fulfill(id, hash)
            ? RedirectTo(Home + "?verified=1").With("status", "Your email address has been verified.")
            : StatusCode(StatusCodes.Status403Forbidden);

    public async Task<IActionResult> Send()
    {
        var user = Auth.User<User>()!;
        if (user.HasVerifiedEmail()) return RedirectTo(Home);

        // At most 6 emails a minute per user.
        if (!await RateLimiter.Attempt($"verify-email:{user.Id}", 6, user.SendEmailVerificationNotification))
            return Back().With("status", "Too many requests. Please wait a minute.");
        return Back().With("status", "A new verification link has been sent to your email address.");
    }
}
