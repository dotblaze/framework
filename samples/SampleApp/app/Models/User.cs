namespace SampleApp.Models;

public class User : Model<User>, IAuthenticatable, INotifiable, ICanResetPassword, IMustVerifyEmail, IHasApiTokens, ITwoFactorAuthenticatable, DotBlaze.Passkeys.IPasskeyUser, DotBlaze.Panel.IPanelEmailMfa, DotBlaze.Panel.Contracts.IHasTenants
{
    public long Id { get; set; }
    [Fillable] public string Name { get; set; } = "";
    [Fillable] public string Email { get; set; } = "";
    public DateTime? EmailVerifiedAt { get; set; }
    [Fillable, Hidden, Cast(typeof(Hashed))] public string Password { get; set; } = "";
    [Hidden] public string? RememberToken { get; set; }
    [Hidden] public string? TwoFactorSecret { get; set; }
    [Hidden] public string? TwoFactorRecoveryCodes { get; set; }
    [Hidden] public bool PanelEmailMfaEnabled { get; set; }
    public DateTime? TwoFactorConfirmedAt { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public List<Post> Posts { get; set; } = [];
    // This sample uses each user's personal workspace as a tenant.
    async Task<IEnumerable<object>> DotBlaze.Panel.Contracts.IHasTenants.GetTenants(DotBlaze.Panel.PanelOptions panel) =>
        panel.IdValue == "teams" ? await DotBlaze.Panel.Teams.Teams.For(this) :
        panel.IdValue == "editorial"
            ? await Editorial.EditorialTeam.Where(t => t.AdminId == Id || t.EditorId == Id || t.ReviewerId == Id).Get()
            : [this];

    async Task<bool> DotBlaze.Panel.Contracts.IHasTenants.CanAccessTenant(object tenant) =>
        EmailVerifiedAt is not null && (tenant is User user && user.Id == Id ||
            tenant is Editorial.EditorialTeam team && team.Includes(Id) ||
            tenant is DotBlaze.Panel.Teams.Team workspace && await DotBlaze.Panel.Teams.Teams.Contains(workspace.Id,
                DotBlaze.Panel.Teams.Teams.Key(this)));
}
