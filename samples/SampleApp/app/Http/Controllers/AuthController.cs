using Microsoft.AspNetCore.Mvc;
using SampleApp.Models;
using SampleApp.Requests;

namespace SampleApp.Controllers;

public class AuthController : BaseController
{
    public IActionResult ShowLogin() => View("Login");

    public async Task<IActionResult> Login(LoginRequest request)
    {
        if (await Auth.Attempt(new { request.Email, request.Password }, request.Remember))
            return Intended("/posts");

        return Back().WithErrors(new { Email = "These credentials do not match our records." }).WithInput();
    }

    public IActionResult ShowRegister() => View("Register");

    public async Task<IActionResult> Register(RegisterRequest request)
    {
        var user = await Models.User.Create(new { request.Name, request.Email, request.Password });
        await Auth.Login(user);
        return RedirectTo("/posts");
    }

    public async Task<IActionResult> Logout()
    {
        await Auth.Logout();
        return RedirectTo("/");
    }
}
