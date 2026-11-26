using Microsoft.AspNetCore.Mvc;
using SampleApp.Requests;

namespace SampleApp.Controllers;

/// <summary>Forgot password: email a reset link, then choose a new password.</summary>
public class PasswordResetController : BaseController
{
    public IActionResult Forgot() => View("auth/ForgotPassword");

    public async Task<IActionResult> SendLink(ForgotPasswordRequest request)
    {
        var status = await Password.SendResetLink(new { request.Email });
        return status == PasswordStatus.ResetLinkSent
            ? Back().With("status", status.Message())
            : Back().WithErrors(new { Email = status.Message() }).WithInput();
    }

    public IActionResult Show(string token, string? email) => View("auth/ResetPassword", (token, email ?? ""));

    public async Task<IActionResult> Store(ResetPasswordRequest request)
    {
        var status = await Password.Reset(new { request.Email, request.Token, request.Password }, async (user, password) =>
        {
            // A new remember token logs out devices that were remembered with the old password.
            user.SetRememberToken(Str.Random(60));
            await ((Models.User)user).Update(new { Password = password });
        });

        return status == PasswordStatus.PasswordReset
            ? RedirectRoute("login").With("status", status.Message())
            : Back().WithErrors(new { Email = status.Message() }).WithInput();
    }
}
