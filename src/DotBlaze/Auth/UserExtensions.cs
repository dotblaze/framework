namespace DotBlaze;

/// <summary>
/// The default interface methods of <see cref="IAuthenticatable"/>, <see cref="IMustVerifyEmail"/> and
/// <see cref="ICanResetPassword"/>, callable on the model type itself (<c>user.HasVerifiedEmail()</c>).
/// C# only exposes default interface methods through the interface; these forward to it, so a model that
/// implements one of the methods itself still gets its own version.
/// </summary>
public static class UserExtensions
{
    public static object GetAuthIdentifier(this IAuthenticatable user) => user.GetAuthIdentifier();
    public static string? GetRememberToken(this IAuthenticatable user) => user.GetRememberToken();
    public static void SetRememberToken(this IAuthenticatable user, string token) => user.SetRememberToken(token);

    public static bool HasVerifiedEmail(this IMustVerifyEmail user) => user.HasVerifiedEmail();
    public static Task MarkEmailAsVerified(this IMustVerifyEmail user) => user.MarkEmailAsVerified();
    public static Task SendEmailVerificationNotification(this IMustVerifyEmail user) => user.SendEmailVerificationNotification();
    public static string GetEmailForVerification(this IMustVerifyEmail user) => user.GetEmailForVerification();

    public static Task SendPasswordResetNotification(this ICanResetPassword user, string token) => user.SendPasswordResetNotification(token);
    public static string GetEmailForPasswordReset(this ICanResetPassword user) => user.GetEmailForPasswordReset();
}
