using Microsoft.AspNetCore.Mvc;
using SampleApp.Models;
using SampleApp.Requests;

namespace SampleApp.Controllers;

public class AuthController : BaseController
{
    // Where users go after logging in or registering.
    const string Home = "/posts";

    public IActionResult ShowLogin() => View("Login");

    public async Task<IActionResult> Login(LoginRequest request)
    {
        if (await Auth.Attempt(new { request.Email, request.Password }, request.Remember))
            return Intended(Home);

        return Back().WithErrors(new { Email = "These credentials do not match our records." }).WithInput();
    }

    public IActionResult ShowRegister() => View("Register");

    public async Task<IActionResult> Register(RegisterRequest request)
    {
        var user = await Models.User.Create(new { request.Name, request.Email, request.Password });
        await Auth.Login(user);
        return RedirectTo(Home);
    }

    public async Task<IActionResult> Logout()
    {
        await Auth.Logout();
        return RedirectTo("/");
    }
}
