using Microsoft.AspNetCore.Mvc;
using SampleApp.Models;

namespace SampleApp.Controllers;

/// <summary>Only in tests: pages behind a second guard, "staff" (see tests/SampleApp.Tests/GuardTest.cs).</summary>
public class GuardController : BaseController
{
    public IActionResult Who() => Json(new { current = Auth.Id(), web = Auth.Guard("web").Id(), staff = Auth.Guard("staff").Id() });

    public async Task<IActionResult> Login(string email, string password) =>
        await Auth.Attempt(new { Email = email, Password = password }, remember: true) ? Json(new { id = Auth.Id() }) : Unauthorized();

    public async Task<IActionResult> Logout()
    {
        await Auth.Logout();
        return NoContent();
    }

    public async Task<IActionResult> Devices(string password) => await Auth.LogoutOtherDevices(password) ? NoContent() : Unauthorized();

    public async Task<IActionResult> StartChallenge()
    {
        await TwoFactor.Challenge(Auth.User<User>()!);
        return NoContent();
    }

    public async Task<IActionResult> Challenged() => Json(new { id = (await TwoFactor.ChallengedUser())?.GetAuthIdentifier() });

    public async Task<IActionResult> ResetToken() => Content(await Password.CreateToken(Auth.User<User>()!));
}
