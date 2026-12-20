namespace DotBlaze.Panel.Teams;

/// <summary>Register on a non-tenant panel so invitations are accessible before joining a team.</summary>
public sealed class TeamManager(Func<string, Task<IAuthenticatable?>> recipient,
    Func<string[], Task<Dictionary<string, string>>> labels, Func<IAuthenticatable, Team, Task> notify) : Contracts.IPlugin
{
    public string GetId() => "team-manager";
    public void Register(Panel panel) => panel.Pages(typeof(ManageTeams));
    internal static TeamManager Current => PanelContext.Current.Panel is { HasTenancy: false } panel
        && panel.GetPlugin("team-manager") is TeamManager plugin ? plugin : throw new AuthorizationException();
    internal Task<Dictionary<string, string>> Labels(string[] keys) => labels(keys);
    internal async Task Invite(long id, long revision, string email)
    {
        var actor = Teams.Actor;
        if (!await Teams.Contains(id, actor) || (await Team.Query().AsNoTracking().FindOrFail(id)).OwnerKey != actor
            && !await Teams.Access(id).HasPermission(actor, "team.invite")) throw new AuthorizationException();
        var user = await recipient(email.Trim()) ?? throw new TeamConflictException("Select an eligible registered account.");
        await Teams.Invite(id, revision, Teams.Key(user), team => notify(user, team));
    }
}

public sealed class ManageTeams : Pages.Page
{
    public override string Slug => "teams";
    public override string? View => "/Views/Teams/Page.blade.html";
}

public sealed record TeamRow(Team Team, string[] Members, bool CanInvite);

[LiveName("panel::teams")]
public sealed class TeamComponent(PanelRuntime runtime) : LiveComponent
{
    [Locked] public string PanelId { get; set; } = "";
    public string TeamName { get; set; } = "";
    public Dictionary<string, string> Email { get; set; } = [];
    public string? Message { get; private set; }
    public List<TeamRow> Rows { get; private set; } = [];
    public List<Invitation> Invitations { get; private set; } = [];
    public Dictionary<string, string> Labels { get; private set; } = [];
    public override string View => "/Views/Teams/Manager.blade.html";
    public override Task Mount() => Initialize();
    public override Task Hydrate() => Initialize();
    async Task Initialize()
    {
        await runtime.Initialize(PanelId);
        _ = TeamManager.Current;
    }

    public override async Task Rendering()
    {
        Rows.Clear();
        Email ??= [];
        var user = Auth.User<IAuthenticatable>() ?? throw new AuthorizationException();
        foreach (var team in await Teams.For(user))
            Rows.Add(new(team, await Teams.MemberKeys(team.Id), team.OwnerKey == Teams.Actor ||
                await Teams.Access(team.Id).HasPermission(Teams.Actor, "team.invite")));
        Labels = await TeamManager.Current.Labels(Rows.SelectMany(r => r.Members).Distinct().ToArray());
        Invitations = await Teams.Pending();
    }

    async Task Change(Func<Task> action, string success)
    {
        try { await action(); Message = success; TeamName = ""; Email = []; }
        catch (TeamConflictException conflict) { Message = conflict.Message; }
    }

    public Task CreateTeam() => Change(() => Teams.Create(TeamName ?? ""), "Team created.");
    public Task Invite(long id, long revision) =>
        Change(() => TeamManager.Current.Invite(id, revision, Email?.GetValueOrDefault("team" + id) ?? ""), "Invitation sent.");
    public Task Accept(long id, string code) => Change(() => Teams.Accept(id, code), "Invitation accepted.");
    public Task Transfer(long id, long revision, string user) => Change(() => Teams.Transfer(id, revision, user), "Ownership transferred.");
    public Task Remove(long id, long revision, string user) => Change(() => Teams.Remove(id, revision, user), "Membership ended.");
}
