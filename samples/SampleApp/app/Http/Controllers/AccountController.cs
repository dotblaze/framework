using Microsoft.AspNetCore.Mvc;
using SampleApp.Models;

namespace SampleApp.Controllers;

/// <summary>Account settings; both routes ask for the password first ("password.confirm").</summary>
public class AccountController : BaseController
{
    public async Task<IActionResult> Show() => View("settings/Show", await Auth.User<User>()!.Load(u => u.Posts));

    public async Task<IActionResult> Destroy()
    {
        var user = Auth.User<User>()!;
        await Auth.Logout();
        await DotBlaze.Passkeys.Passkeys.DeleteAll(user);
        await user.Delete();   // their posts are deleted with them (cascade)
        return RedirectTo("/").With("status", __("Your account has been deleted."));
    }
}
