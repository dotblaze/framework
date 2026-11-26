namespace SampleApp.Models;

public class User : Model<User>, IAuthenticatable, INotifiable, ICanResetPassword, IMustVerifyEmail, IHasApiTokens, ITwoFactorAuthenticatable
{
    public long Id { get; set; }
    [Fillable] public string Name { get; set; } = "";
    [Fillable] public string Email { get; set; } = "";
    public DateTime? EmailVerifiedAt { get; set; }
    [Fillable, Hidden, Cast(typeof(Hashed))] public string Password { get; set; } = "";
    [Hidden] public string? RememberToken { get; set; }
    [Hidden] public string? TwoFactorSecret { get; set; }
    [Hidden] public string? TwoFactorRecoveryCodes { get; set; }
    public DateTime? TwoFactorConfirmedAt { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public List<Post> Posts { get; set; } = [];
}
