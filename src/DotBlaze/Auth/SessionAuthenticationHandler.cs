using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace DotBlaze;

internal sealed class SessionAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        await ServiceScope.Use(Context.RequestServices, () => Context.RequestServices.GetRequiredService<AuthManager>().LoadUser(Context));
        return Context.User.Identity?.IsAuthenticated == true
            ? AuthenticateResult.Success(new AuthenticationTicket(Context.User, Scheme.Name))
            : AuthenticateResult.NoResult();
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        if (Request.WantsJson()) Response.StatusCode = StatusCodes.Status401Unauthorized;
        else Response.Redirect(Context.RequestServices.GetRequiredService<AuthOptions>().LoginPath);
        return Task.CompletedTask;
    }
}
