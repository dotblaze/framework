using Microsoft.AspNetCore.Mvc;
using SampleApp.Models;

namespace SampleApp.Controllers.Api;

/// <summary>API tokens for mobile apps and scripts: trade an email and password for a token, then send it as a Bearer token.</summary>
public class TokenController : BaseController
{
    public sealed record TokenRequest(string Email, string Password, string DeviceName, string[]? Abilities);

    public async Task<IActionResult> Store([FromBody] TokenRequest request)
    {
        if (await Auth.Validate(new { request.Email, request.Password }) is not User user)
            return UnprocessableEntity(new { message = "The provided credentials are incorrect.", errors = new { email = new[] { "The provided credentials are incorrect." } } });
        if (TwoFactor.Enabled(user))
            return StatusCode(403, new { message = "Two-factor authentication is required. Password-only token issuance is disabled for this account." });
        var token = await user.CreateToken(request.DeviceName, request.Abilities);
        return Json(new { token = token.PlainTextToken, abilities = token.AccessToken.AbilityList });
    }

    /// <summary>The user the token belongs to.</summary>
    public IActionResult Me() => Json(Auth.User<User>());

    /// <summary>Revoke the token used for this request.</summary>
    public async Task<IActionResult> Destroy()
    {
        if (Auth.User<User>()!.CurrentAccessToken() is { } token) await token.Delete();
        return NoContent();
    }
}
