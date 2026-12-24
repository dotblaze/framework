using System.Security.Cryptography;
using System.Text;

namespace DotBlaze;

/// <summary>
/// A user that can reset a forgotten password. Uses the Email property; the reset link is sent with the
/// <see cref="ResetPassword"/> notification (the user must also be <see cref="INotifiable"/>). Implement
/// <c>SendPasswordResetNotification</c> on the model to send your own.
/// </summary>
public interface ICanResetPassword
{
    string GetEmailForPasswordReset() => (string)GetType().GetProperty("Email")!.GetValue(this)!;

    Task SendPasswordResetNotification(string token) =>
        Notification.Send(this, new ResetPassword { Token = token, Email = GetEmailForPasswordReset() });
}

public enum PasswordStatus { ResetLinkSent, PasswordReset, InvalidUser, InvalidToken, Throttled }

public static class PasswordStatusExtensions
{
    /// <summary>The message to show the user, like Laravel's lang/en/passwords.php.</summary>
    public static string Message(this PasswordStatus status) => status switch
    {
        PasswordStatus.ResetLinkSent => "We have emailed your password reset link.",
        PasswordStatus.PasswordReset => "Your password has been reset.",
        PasswordStatus.InvalidUser => "We can't find a user with that email address.",
        PasswordStatus.InvalidToken => "This password reset token is invalid.",
        PasswordStatus.Throttled => "Please wait before retrying.",
        _ => status.ToString(),
    };
}

/// <summary>Dispatched after a password was reset through <see cref="Password.Reset"/>.</summary>
public sealed record PasswordReset(IAuthenticatable User) : IEvent;

/// <summary>
/// Laravel's Password broker. Tokens live in the password_reset_tokens table (email, token, created_at), hashed,
/// one per email. Config: auth.passwords.expire (minutes, default 60), auth.passwords.throttle (seconds, default 60).
/// </summary>
public static class Password
{
    const string Table = "password_reset_tokens";

    static IConfiguration Config => Facade.Resolve<IConfiguration>();
    static int ExpireMinutes => Config.GetValue("auth:passwords:expire", 60);
    static int ThrottleSeconds => Config.GetValue("auth:passwords:throttle", 60);

    /// <summary>Find the user (e.g. <c>new { request.Email }</c>), create a token, and send the reset link.</summary>
    public static Task<PasswordStatus> SendResetLink(object credentials) =>
        SendResetLink(credentials, (user, token) => user.SendPasswordResetNotification(token));

    internal static async Task<PasswordStatus> SendResetLink(object credentials, Func<ICanResetPassword, string, Task> notify)
    {
        if (await FindUser(credentials) is not { } user) return PasswordStatus.InvalidUser;
        if (await Rows.Where("email", Key(user)).First() is { } row && Age(row) < TimeSpan.FromSeconds(ThrottleSeconds))
            return PasswordStatus.Throttled;

        await notify(user, await CreateToken(user));
        return PasswordStatus.ResetLinkSent;
    }

    /// <summary>
    /// Check the token (credentials: Email, Token, Password), then call <paramref name="reset"/> with the user and the new
    /// password to save it. The token is deleted and <see cref="PasswordReset"/> dispatched.
    /// </summary>
    public static async Task<PasswordStatus> Reset(object credentials, Func<IAuthenticatable, string, Task> reset)
    {
        var values = Naming.ToDictionary(credentials);
        string Take(string name) => values.FirstOrDefault(kv => Naming.Normalize(kv.Key) == name).Value?.ToString() ?? "";
        var token = Take("token");
        var password = Take("password");

        if (await FindUser(new Dictionary<string, object?> { ["Email"] = Take("email") }) is not { } user) return PasswordStatus.InvalidUser;
        if (!await TokenExists(user, token)) return PasswordStatus.InvalidToken;

        var authUser = (IAuthenticatable)user;
        var claimed = false;
        await DB.Transaction(async () =>
        {
            claimed = await Rows.Where("email", Key(user)).Where("token", Digest(token)).Delete() == 1;
            if (claimed) await reset(authUser, password);
        });
        if (!claimed) return PasswordStatus.InvalidToken;
        await Event.Dispatch(new PasswordReset(authUser));
        return PasswordStatus.PasswordReset;
    }

    /// <summary>A new token for the user, replacing any previous one. Only its hash is stored.</summary>
    public static async Task<string> CreateToken(ICanResetPassword user)
    {
        var token = Str.Random(64);
        await DeleteToken(user);
        await Rows.Insert(new Dictionary<string, object?>
        {
            ["email"] = Key(user),
            ["token"] = Digest(token),
            ["created_at"] = Date.UtcNow.UtcDateTime,
        });
        return token;
    }

    public static async Task<bool> TokenExists(ICanResetPassword user, string token)
    {
        if (await Rows.Where("email", Key(user)).First() is not { } row) return false;
        if (Age(row) > TimeSpan.FromMinutes(ExpireMinutes)) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(row["token"]?.ToString() ?? ""), Encoding.ASCII.GetBytes(Digest(token)));
    }

    // The same address can belong to a user of each guard, and a link for one must not reset the other's password.
    static string Key(ICanResetPassword user)
    {
        var options = Facade.Resolve<AuthOptions>();
        var guard = user.GetType() == options.UserType ? null : options.Guards.FirstOrDefault(g => g.UserType == user.GetType());
        return guard is null ? user.GetEmailForPasswordReset() : $"{guard.Name}|{user.GetEmailForPasswordReset()}";
    }

    // A reset link can be opened right after it was made.
    static TableQuery Rows => DB.Connection().OnWriteConnection().Table(Table);

    public static Task DeleteToken(ICanResetPassword user) => Rows.Where("email", Key(user)).Delete();

    static async Task<ICanResetPassword?> FindUser(object credentials)
    {
        var user = await Facade.Resolve<AuthManager>().FindUser(Naming.ToDictionary(credentials));
        return user is null ? null : user as ICanResetPassword
            ?? throw new InvalidOperationException($"{user.GetType().Name} must implement ICanResetPassword (and INotifiable) to reset passwords.");
    }

    static TimeSpan Age(Dictionary<string, object?> row)
    {
        var created = (DateTime)Values.To(row["created_at"], typeof(DateTime))!;
        return Date.UtcNow.UtcDateTime - DateTime.SpecifyKind(created, DateTimeKind.Utc);
    }

    // Tokens are 64 random characters, so a fast hash is enough (no need for a slow password hash).
    static string Digest(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

/// <summary>The built-in reset link email (Laravel's ResetPassword notification), linking to the "password.reset" route.</summary>
public sealed class ResetPassword : Notification
{
    public string Token { get; set; } = "";
    public string Email { get; set; } = "";

    public override string[] Via(object notifiable) => ["mail"];

    public override MailMessage ToMail(object notifiable)
    {
        var minutes = Facade.Resolve<IConfiguration>().GetValue("auth:passwords:expire", 60);
        return new MailMessage()
            .Subject("Reset Password Notification")
            .Line("You are receiving this email because we received a password reset request for your account.")
            .Action("Reset Password", URL.Route("password.reset", new { token = Token, email = Email }))
            .Line($"This password reset link will expire in {minutes} minutes.")
            .Line("If you did not request a password reset, no further action is required.");
    }
}
