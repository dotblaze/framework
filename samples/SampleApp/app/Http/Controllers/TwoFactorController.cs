using Microsoft.AspNetCore.Mvc;
using SampleApp.Models;

namespace SampleApp.Controllers;

/// <summary>Turning two-factor authentication on and off on the settings page (behind "password.confirm").</summary>
public class TwoFactorController : BaseController
{
    static User CurrentUser => Auth.User<User>()!;

    public async Task<IActionResult> Enable()
    {
        await TwoFactor.Enable(CurrentUser);
        return RedirectRoute("settings");
    }

    public async Task<IActionResult> Confirm([FromForm] string? code)
    {
        if (string.IsNullOrEmpty(code) || !await TwoFactor.Confirm(CurrentUser, code))
            return RedirectRoute("settings").WithErrors(new { Code = "The provided two factor authentication code was invalid." });
        return RedirectRoute("settings").With("status", "Two-factor authentication is now on.");
    }

    public async Task<IActionResult> RecoveryCodes()
    {
        await TwoFactor.RegenerateRecoveryCodes(CurrentUser);
        return RedirectRoute("settings");
    }

    public async Task<IActionResult> Disable()
    {
        await TwoFactor.Disable(CurrentUser);
        return RedirectRoute("settings").With("status", "Two-factor authentication is now off.");
    }
}
