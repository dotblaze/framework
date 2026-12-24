using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace DotBlaze.Passkeys;

/// <summary>The endpoints of <see cref="Passkeys.Routes"/>. They speak JSON; <c>/_dotblaze/passkeys.js</c> calls them.</summary>
public sealed class PasskeyController(AuthOptions options) : BaseController
{
    public sealed record LoginInput(JsonElement Credential, bool Remember = false);
    public sealed record ConfirmInput(JsonElement Credential);
    public sealed record RegisterInput(JsonElement Credential, string? Name);

    static string Guard => Facade.Resolve<AuthManager>().GuardName;

    public async Task<IActionResult> LoginOptions() => Options(await Passkeys.LoginOptions());

    public Task<IActionResult> Login([FromBody] LoginInput input) => Answer(async () =>
    {
        await Auth.Login(await Passkeys.Validate(input.Credential), input.Remember);
        return Json(new { redirect = Intended(options.Guard(Guard).Home).Url });
    });

    public async Task<IActionResult> ConfirmOptions() => Options(await Passkeys.ConfirmationOptions());

    public Task<IActionResult> Confirm([FromBody] ConfirmInput input) => Answer(async () =>
    {
        await Passkeys.Confirm(input.Credential);
        return Json(new { redirect = Intended(options.Guard(Guard).Home).Url });
    });

    public async Task<IActionResult> RegisterOptions() => Options(await Passkeys.RegistrationOptions());

    public Task<IActionResult> Register([FromBody] RegisterInput input) => Answer(async () =>
    {
        var name = input.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 255) return Invalid("name", "Give the passkey a name of at most 255 characters.");
        var passkey = await Passkeys.Register(name, input.Credential);
        return Json(new { status = "passkey-registered", id = passkey.Id, name = passkey.Name });
    });

    public async Task<IActionResult> Destroy(long id) =>
        !await Passkeys.Delete(Auth.User<IAuthenticatable>()!, id) ? NotFound()
        : Request.WantsJson() ? Json(new { status = "passkey-deleted" })
        : Back().With("status", "passkey-deleted");

    ContentResult Options(string json)
    {
        Response.Headers.CacheControl = "no-store";
        return Content(json, "application/json; charset=utf-8");
    }

    // The reason goes to the log: a visitor must not learn whether a passkey exists.
    async Task<IActionResult> Answer(Func<Task<IActionResult>> action)
    {
        try { return await action(); }
        catch (PasskeyException e)
        {
            Passkeys.Log.LogInformation("Passkey refused: {Reason}", e.Message);
            return Invalid("credential", "The passkey could not be verified. Please try again.");
        }
    }

    UnprocessableEntityObjectResult Invalid(string field, string message) =>
        UnprocessableEntity(new { message, errors = new Dictionary<string, string[]> { [field] = [message] } });
}
