using System.Security.Cryptography;
using System.Text;

namespace DotBlaze;

/// <summary>
/// A user that must verify the email address (Laravel's MustVerifyEmail). Uses the Email and EmailVerifiedAt
/// (email_verified_at column) properties. The link is sent with the <see cref="VerifyEmail"/> notification
/// (the user must also be <see cref="INotifiable"/>).
/// </summary>
public interface IMustVerifyEmail
{
    string GetEmailForVerification() => (string)GetType().GetProperty("Email")!.GetValue(this)!;

    bool HasVerifiedEmail() => VerifiedAtProperty().GetValue(this) is not null;

    /// <summary>Set EmailVerifiedAt and save the model.</summary>
    async Task MarkEmailAsVerified()
    {
        VerifiedAtProperty().SetValue(this, Date.UtcNow.UtcDateTime);
        if (this is IModel model) await model.Save();
    }

    Task SendEmailVerificationNotification() => Notification.Send(this, new VerifyEmail());

    private PropertyInfo VerifiedAtProperty() => GetType().GetProperty("EmailVerifiedAt")
        ?? throw new InvalidOperationException($"{GetType().Name} needs an EmailVerifiedAt property (email_verified_at column).");
}

/// <summary>Dispatched when a user verifies the email address.</summary>
public sealed record Verified(IAuthenticatable User) : IEvent;

public static class EmailVerification
{
    /// <summary>
    /// For the "verification.verify" route: if <paramref name="id"/> and <paramref name="hash"/> belong to the logged-in user,
    /// mark the email verified (dispatching <see cref="Verified"/>) and return true. Use it behind the "auth" and "signed" middleware.
    /// </summary>
    public static async Task<bool> Fulfill(string id, string hash)
    {
        if (Facade.Resolve<AuthManager>().User is not IMustVerifyEmail user) return false;
        var auth = (IAuthenticatable)user;
        if (!string.Equals(Convert.ToString(auth.GetAuthIdentifier(), System.Globalization.CultureInfo.InvariantCulture), id, StringComparison.Ordinal)) return false;
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(user)), Encoding.ASCII.GetBytes(hash))) return false;

        if (!user.HasVerifiedEmail())
        {
            await user.MarkEmailAsVerified();
            await Event.Dispatch(new Verified(auth));
        }
        return true;
    }

    /// <summary>The {hash} route parameter: SHA-256 of the email, so a link stops working when the email changes.</summary>
    public static string Hash(IMustVerifyEmail user) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(user.GetEmailForVerification().ToLowerInvariant()))).ToLowerInvariant();

    /// <summary>The signed link used in <see cref="VerifyEmail"/>; expires after auth.verification.expire minutes (default 60).</summary>
    public static string Url(IMustVerifyEmail user)
    {
        var minutes = Facade.Resolve<IConfiguration>().GetValue("auth:verification:expire", 60);
        return URL.TemporarySignedRoute("verification.verify", TimeSpan.FromMinutes(minutes),
            new { id = ((IAuthenticatable)user).GetAuthIdentifier(), hash = Hash(user) });
    }
}

/// <summary>The built-in verification email (Laravel's VerifyEmail notification), linking to the signed "verification.verify" route.</summary>
public sealed class VerifyEmail : Notification
{
    public override string[] Via(object notifiable) => ["mail"];

    public override MailMessage ToMail(object notifiable) => new MailMessage()
        .Subject("Verify Email Address")
        .Line("Please click the button below to verify your email address.")
        .Action("Verify Email Address", EmailVerification.Url((IMustVerifyEmail)notifiable))
        .Line("If you did not create an account, no further action is required.");
}

/// <summary>
/// Middleware "verified": a logged-in user who must verify the email and has not yet is redirected to the
/// "verification.notice" route (403 for JSON). Put it after "auth".
/// </summary>
public sealed class EnsureEmailIsVerified : IRouteMiddleware
{
    public Task Handle(HttpContext context, Func<Task> next)
    {
        if (Facade.Resolve<AuthManager>().User is not IMustVerifyEmail user || user.HasVerifiedEmail()) return next();

        if (context.Request.WantsJson())
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return context.Response.WriteAsJsonAsync(new { message = "Your email address is not verified." });
        }
        context.Response.Redirect(URL.Route("verification.notice", absolute: false));
        return Task.CompletedTask;
    }
}
