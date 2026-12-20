using DotBlaze.Permission;
using DotBlaze.Tenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.Panel.Teams;

public sealed class TeamProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config) =>
        services.AddMvcCore().AddApplicationPart(typeof(TeamProvider).Assembly);
}

[Migration("2026_12_21_000002_create_teams")]
public sealed class CreateTeams : Migration
{
    public override void Up()
    {
        Schema.Create("teams", t =>
        {
            t.Id();
            t.String("name", 100);
            t.String("owner_key", 192);
            t.BigInteger("revision");
        });
        Schema.Create("team_members", t =>
        {
            t.Id();
            t.ForeignId("team_id").Constrained("teams");
            t.String("user_key", 192).Index();
            t.Unique("team_id", "user_key");
        });
        Schema.Create("team_invitations", t =>
        {
            t.Id();
            t.ForeignId("team_id").Constrained("teams");
            t.String("recipient", 192).Index();
            t.String("invitation", 32).Unique();
            t.BigInteger("expires");
            t.Unique("team_id", "recipient");
        });
    }
    public override void Down()
    {
        Schema.DropIfExists("team_invitations");
        Schema.DropIfExists("team_members");
        Schema.DropIfExists("teams");
    }
}

public sealed class Team : Model<Team>
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string OwnerKey { get; set; } = "";
    public long Revision { get; set; }
}

public sealed class Invitation
{
    public long TeamId { get; set; }
    public string Name { get; set; } = "";
    public string InvitationCode { get; set; } = "";
}

public sealed class TeamConflictException(string message) : InvalidOperationException(message);

/// <summary>All management operations derive the actor from the authenticated session.</summary>
public static class Teams
{
    public static string Key(IAuthenticatable user) => Permissions.Identity("user", user.GetAuthIdentifier());
    public static string Actor => Key(Auth.User<IAuthenticatable>() ?? throw new AuthorizationException());
    static TableQuery Members(long id) => DB.Table("team_members").Where("team_id", id);
    static TableQuery Invitations(long id) => DB.Table("team_invitations").Where("team_id", id);
    public static Task<bool> Contains(long id, string user) => Members(id).Where("user_key", user).Exists();

    public static async Task<List<Team>> For(IAuthenticatable user)
    {
        var ids = (await DB.Table("team_members").Where("user_key", Key(user)).Pluck("team_id")).Select(x => Convert.ToInt64(x)).ToArray();
        if (ids.Length == 0) return [];
        return (await Team.Where(t => ids.Contains(t.Id)).AsNoTracking().OrderBy(t => t.Name).Get()).ToList();
    }

    internal static async Task<string[]> MemberKeys(long id)
    {
        if (!await Contains(id, Actor)) throw new AuthorizationException();
        return (await Members(id).Pluck("user_key")).Cast<string>().ToArray();
    }

    public static Task<List<Invitation>> Pending() => DB.Table("team_invitations")
        .Join("teams", "teams.id", "=", "team_invitations.team_id")
        .Where("recipient", Actor).Where("expires", ">", Date.UtcNow.UtcTicks)
        .Select("team_id", "name", "invitation as invitation_code").Get<Invitation>();

    public static async Task<long> Create(string name)
    {
        name = name.Trim();
        if (name.Length is < 1 or > 100 || name.Any(char.IsControl)) throw new TeamConflictException("Enter a team name of 1–100 characters.");
        var user = Actor;
        long id = 0;
        await DB.Transaction(async () =>
        {
            id = await DB.Table("teams").InsertGetId(new { name, owner_key = user, revision = 1L });
            await DB.Table("team_members").Insert(new { team_id = id, user_key = user });
        });
        return id;
    }

    // Serialize membership changes and re-check membership and ownership inside the write transaction.
    static Task Change(long id, long revision, Func<Team, string, Task> update) => DB.Transaction(async () =>
    {
        var actor = Actor;
        if (await DB.Table("teams").Where("id", id).Where("revision", revision).Increment("revision") != 1)
            throw new TeamConflictException("Team changed. Reload before retrying.");
        if (!await Contains(id, actor)) throw new AuthorizationException();
        await update(await Team.Query().AsNoTracking().FindOrFail(id), actor);
    });

    public static Task Invite(long id, long revision, string recipient, Func<Team, Task> notify) =>
        Change(id, revision, async (team, actor) =>
        {
            if (actor != team.OwnerKey && !await Access(id).HasPermission(actor, "team.invite")) throw new AuthorizationException();
            if (await Contains(id, recipient)) throw new TeamConflictException("This user is already a member.");
            await Invitations(id).Where("recipient", recipient).Delete();
            await DB.Table("team_invitations").Insert(new
            {
                team_id = id, recipient, invitation = Guid.NewGuid().ToString("N"), expires = Date.UtcNow.AddDays(7).UtcTicks
            });
            await DB.AfterCommit(() => notify(team));
        });

    public static Permissions Access(long teamId) => new($"team:{teamId}", ["team.invite"], key => Contains(teamId, key));

    public static Task Accept(long id, string code) => DB.Transaction(async () =>
    {
        var user = Actor;
        if (await DB.Table("teams").Where("id", id).Increment("revision") != 1 ||
            await Invitations(id).Where("recipient", user).Where("invitation", code).Where("expires", ">", Date.UtcNow.UtcTicks).Delete() != 1)
            throw new AuthorizationException();
        await DB.Table("team_members").Insert(new { team_id = id, user_key = user });
    });

    public static Task Transfer(long id, long revision, string successor) => Change(id, revision, async (team, user) =>
    {
        if (user != team.OwnerKey || !await Contains(id, successor)) throw new AuthorizationException();
        await DB.Table("teams").Where("id", id).Update(new { owner_key = successor });
    });

    public static Task Remove(long id, long revision, string target) => Change(id, revision, async (team, user) =>
    {
        if (user != target && user != team.OwnerKey || !await Contains(id, target)) throw new AuthorizationException();
        if (target == team.OwnerKey) throw new TeamConflictException("Transfer ownership before leaving.");
        var grants = Access(id);
        var directory = await grants.Read();
        if (directory.Roles.Any(r => r.Members.Contains(target))) await grants.SyncRoles(target, [], directory.Revision);
        await Members(id).Where("user_key", target).Delete();
    });
}

/// <summary>Bridge the authorized Panel tenant to model, storage, cache and queue operations.</summary>
public sealed class TeamTenant : Contracts.IPlugin
{
    public string GetId() => "team-tenant";
    public void Register(Panel panel) => panel.Tenant<Team>();
    public Task Boot(PanelContext context)
    {
        if (context.Tenant is Team team) Tenant.Enter(team.Id);
        return Task.CompletedTask;
    }
}
