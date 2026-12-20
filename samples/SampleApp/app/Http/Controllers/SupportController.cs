using DotBlaze.ActivityLog;
using DotBlaze.Impersonate;
using DotBlaze.Panel.Permission;
using Microsoft.AspNetCore.Mvc;
using SampleApp.Editorial;
using SampleApp.Models;

namespace SampleApp.Controllers;

public sealed record SupportView(long Team, Delegation? Session, string[] Titles);

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class SupportController : BaseController
{
    static async Task<(EditorialTeam Team, SupportSession Access)> Resolve(long id)
    {
        var user = Auth.User<User>() ?? throw new AuthorizationException();
        var team = await EditorialTeam.Query().AsNoTracking().Find(id) ?? throw new AuthorizationException();
        if (team.AdminId != user.Id) throw new AuthorizationException();
        var scope = EditorialTeam.Scope(id);
        var roles = team.Store();
        return (team, new SupportSession(scope,
            async claim => claim.Target == team.EditorId.ToString() && claim.Operator == team.AdminId.ToString() &&
                await roles.HasPermission(EditorialTeam.Subject(user.Id), RoleManager.Manage) &&
                !await roles.HasPermission(EditorialTeam.Subject(team.EditorId), RoleManager.Manage),
            (claim, action) => DB.Transaction(() => new Activity(claim.Tenant, EditorialTeam.Subject(long.Parse(claim.Operator)))
                .Record("support", claim.Target, "support." + action, new Dictionary<string, Change>
                { ["reason"] = new(null, claim.Reason) }))));
    }

    public async Task<IActionResult> Show(long teamId)
    {
        var (team, access) = await Resolve(teamId);
        var active = await access.Current();
        string[] titles = [];
        if (active != null)
        {
            titles = await access.ReadAsTarget(async claim =>
            {
                var editor = await Models.User.FindOrFail(long.Parse(claim.Target));
                return (await Api.DocumentsController.For(team, editor).List()).Select(x => x.DocumentKey).ToArray();
            });
        }
        return View("support", new SupportView(teamId, active, titles));
    }

    public async Task<IActionResult> Start(long teamId, [FromForm] string reason, [FromForm] string password)
    {
        var (team, access) = await Resolve(teamId);
        var user = Auth.User<User>()!;
        if (reason is not { Length: > 0 and <= 160 } || string.IsNullOrEmpty(password) ||
            await RateLimiter.Hit("support:" + user.Id) > 5) throw new AuthorizationException();
        await access.Start(team.EditorId.ToString(), reason, async () =>
            await Auth.Validate(new { user.Email, Password = password }) is User verified && verified.Id == user.Id);
        return RedirectTo($"/_support/{teamId}");
    }

    public async Task<IActionResult> End(long teamId)
    {
        var (_, access) = await Resolve(teamId);
        if (await access.Current() != null) await access.Stop();
        return RedirectTo($"/_support/{teamId}");
    }
}
