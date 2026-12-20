using DotBlaze.Forms.Components;
using DotBlaze.Panel;
using DotBlaze.Panel.Teams;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using DotBlaze.Tenancy;
using SampleApp.Models;
using Schema = DotBlaze.Schemas.Schema;

namespace SampleApp.Workspaces;

public sealed class TeamPanel : PanelProvider
{
    public static TeamManager Manager() => new(
        async email => await User.Where(u => u.Email == email && u.EmailVerifiedAt != null).First(),
        async keys =>
        {
            var ids = keys.Select(k => long.Parse(k.Split(':').Last())).ToArray();
            return ids.Length == 0 ? [] : (await User.Where(u => ids.Contains(u.Id)).Get()).ToDictionary(u => Teams.Key(u), u => u.Email);
        },
        (user, team) => ((User)user).Notify(new Invited(team.Name)));

    sealed class Invited(string name) : Notification
    {
        public override string[] Via(object notifiable) => ["database"];
        public override object ToArray(object notifiable) => new { title = $"Join {name}", url = "/admin/teams" };
    }

    public override DotBlaze.Panel.Panel Panel(DotBlaze.Panel.Panel panel) => panel
        .Id("teams")
        .Theme("~/css/studio.css")
        .Colors(new { primary = DotBlaze.Support.Colors.Color.Indigo })
        .Path("teams").BrandName("Teams").GlobalSearch()
        .Access(_ => Task.FromResult(Auth.User<User>()?.EmailVerifiedAt != null))
        .Plugin(new TeamTenant())
        .Plugin(new DotBlaze.Panel.SavedFilters.SavedFiltersPlugin())
        .Resources(typeof(Notes));

    public override void Boot(WebApplication app)
    {
        Tenant.Protect<TeamNote>();
        Route.AliasMiddleware<TeamAccess>("team");
        Route.Prefix("/work/{tenant}").Middleware("auth", "verified", "team").Group(() =>
        {
            Route.Get<NotesController>("/notes/{note:slug}", c => c.Show)
                .Bind<TeamNote>("note", n => n.Slug).Name("team.notes.show").Can("view", "note");
            Route.Fallback();
            Route.Redirect("/manage", "/admin/teams");
        });
    }
}

public sealed class TeamAccess : TenantMiddleware
{
    protected override Task<bool> CanAccess(HttpContext request, long tenant) => Teams.Contains(tenant, Teams.Actor);
}

public sealed class TeamNote : Model<TeamNote>, ITenantOwned, ISoftDeletes
{
    public long Id { get; set; }
    public long TenantId { get; set; }
    public Team Tenant { get; set; } = null!;
    [Fillable] public string Title { get; set; } = "";
    public string Slug { get; set; } = "";
    public DateTime? DeletedAt { get; set; }
}

public sealed class TeamNotePolicy : Policy<TeamNote>
{
    public Task<bool> ViewAny(User user) => Teams.Contains(Tenant.Id, Teams.Key(user));
    public Task<bool> Create(User user) => ViewAny(user);
    public async Task<bool> View(User user, TeamNote note) => note.TenantId == Tenant.Id && await ViewAny(user);
    public Task<bool> Update(User user, TeamNote note) => View(user, note);
}

public sealed class NotesController : BaseController
{
    public Microsoft.AspNetCore.Mvc.IActionResult Show(TeamNote note) =>
        Json(new { note.Title, url = URL.Route("team.notes.show", new { tenant = Tenant.Id, note }, absolute: false) });
}

public sealed class Notes : DotBlaze.Panel.Resources.Resource<TeamNote>
{
    public override string Slug => "notes";
    public override string Label => "Notes";
    public override Schema Form(Schema schema) => schema.Components(TextInput.Make("Title").Required().MaxLength(160));
    public override Table<TeamNote> Table(Table<TeamNote> table) => table.Columns(TextColumn.Make("Title").Searchable().Sortable(),
        TextColumn.Make("Slug").Toggleable());
    protected override TeamNote NewModel() => new() { Slug = Guid.NewGuid().ToString("N") };
    protected override System.Linq.Expressions.Expression<Func<TeamNote, bool>> GlobalSearch(string term) => n => n.Title.Contains(term);
    protected override string GlobalSearchTitle(TeamNote note) => note.Title;
}
