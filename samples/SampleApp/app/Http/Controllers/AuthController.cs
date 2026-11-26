using Microsoft.AspNetCore.Mvc;
using SampleApp.Models;
using SampleApp.Requests;

namespace SampleApp.Controllers;

public class AuthController : BaseController
{
    // Where users go after logging in or registering.
    const string Home = "/posts";

    // Failed logins allowed per email and IP address before the form is locked for a minute.
    const int MaxAttempts = 5;

    public IActionResult ShowLogin() => View("Login");

    public async Task<IActionResult> Login(LoginRequest request)
    {
        var key = $"login:{request.Email.ToLowerInvariant()}|{HttpContext.Connection.RemoteIpAddress}";
        if (await RateLimiter.TooManyAttempts(key, MaxAttempts))
        {
            var seconds = await RateLimiter.AvailableIn(key);
            return Back().WithErrors(new { Email = $"Too many login attempts. Please try again in {seconds} seconds." }).WithInput();
        }

        var user = await Auth.Validate(new { request.Email, request.Password });
        if (user is null)
        {
            await RateLimiter.Hit(key);
            return Back().WithErrors(new { Email = "These credentials do not match our records." }).WithInput();
        }
        await RateLimiter.Clear(key);

        // With two-factor authentication on, the password is not enough: ask for a code first.
        if (user is ITwoFactorAuthenticatable twoFactor && TwoFactor.Enabled(twoFactor))
        {
            await TwoFactor.Challenge(twoFactor, request.Remember);
            return RedirectRoute("two-factor.login");
        }

        await Auth.Login(user, request.Remember);
        return Intended(Home);
    }

    public IActionResult ShowRegister() => View("Register");

    public async Task<IActionResult> Register(RegisterRequest request)
    {
        var user = await Models.User.Create(new { request.Name, request.Email, request.Password });
        await user.SendEmailVerificationNotification();
        await Auth.Login(user);
        return RedirectTo(Home);
    }

    public async Task<IActionResult> Logout()
    {
        await Auth.Logout();
        return RedirectTo("/");
    }
}
