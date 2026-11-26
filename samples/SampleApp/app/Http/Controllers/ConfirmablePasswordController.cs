using Microsoft.AspNetCore.Mvc;

namespace SampleApp.Controllers;

/// <summary>Asks for the password again before sensitive pages (routes with the "password.confirm" middleware).</summary>
public class ConfirmablePasswordController : BaseController
{
    public IActionResult Show() => View("auth/ConfirmPassword");

    public async Task<IActionResult> Store([FromForm] string? password)
    {
        if (string.IsNullOrEmpty(password) || !Auth.ValidatePassword(password))
            return Back().WithErrors(new { Password = "The provided password is incorrect." });

        await Auth.PasswordConfirmed();
        return Intended("/");
    }
}
