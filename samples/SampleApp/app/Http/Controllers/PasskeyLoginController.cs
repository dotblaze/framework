using Microsoft.AspNetCore.Mvc;

namespace SampleApp.Controllers;

/// <summary>The page to log in with a passkey; DotBlaze.Passkeys has the endpoints it calls.</summary>
public class PasskeyLoginController : BaseController
{
    public IActionResult Show() => View("auth/PasskeyLogin");
}
