using DotBlaze.ActivityLog;
using DotBlaze.Forms.Components;
using DotBlaze.Infolists.Components;
using DotBlaze.Panel;
using DotBlaze.Panel.ActivityLog;
using DotBlaze.Panel.Permission;
using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using SampleApp.Models;
using Schema = DotBlaze.Schemas.Schema;
using static SampleApp.Editorial.EditorialTeam;

namespace SampleApp.Editorial;

public sealed class EditorialPanel : PanelProvider
{
    internal static EditorialTeam Current => PanelContext.Current.Tenant as EditorialTeam ?? throw new AuthorizationException();
    static string Actor => Auth.User<User>() is { } user ? Subject(user.Id) : "system";

    public override DotBlaze.Panel.Panel Panel(DotBlaze.Panel.Panel panel) => panel
        .Id("editorial")
        .Theme("~/css/studio.css")
        .Colors(new { primary = DotBlaze.Support.Colors.Color.Indigo })
        .Path("editorial").BrandName("Editorial")
        .Access(_ => Task.FromResult(Auth.User<User>()?.EmailVerifiedAt is not null))
        .Tenant<EditorialTeam>("Team").GlobalSearch().Resources(typeof(EditorialResource))
        .Plugin(new DotBlaze.Panel.Operations.OperationsPlugin(() =>
        {
            var user = Auth.User<User>() ?? throw new AuthorizationException();
            var team = Current;
            if (!team.Includes(user.Id)) throw new AuthorizationException();
            return EditorialTools.Resolve(team, user);
        }))
        .Plugin(new DotBlaze.Panel.Operations.PlannerPlugin())
        .Plugin(new RoleManager(async context =>
        {
            var team = Current;
            var users = await User.Where(u => u.Id == team.AdminId || u.Id == team.EditorId || u.Id == team.ReviewerId).Get();
            return new(team.Store(), Actor, users.Where(u => u.EmailVerifiedAt != null).ToDictionary(u => Subject(u.Id), u => u.Email));
        }, change => new Activity(change.Scope, change.Operator).Record(change.Kind, change.Target, "roles.changed",
            new Dictionary<string, Change> { ["grants"] = new(string.Join(", ", change.Before), string.Join(", ", change.After)) })))
        .Plugin(new Timeline(async page => page.Record is EditorialPost post && post.TeamId == Current.Id
            && await Gate.Allows("audit.view") ? new(Scope(post.TeamId), "post", post.Id.ToString(), ["Title"]) : null));

    public override void Boot(WebApplication app)
    {
        Gate.Define<User>("audit.view", user => Current.Store().HasPermission(Subject(user.Id), "audit.view"));
        Activity.Observe<EditorialPost>("post", p => p.Id.ToString(), p => new Activity(Scope(p.TeamId), Actor), "Title");
    }
}

public sealed class EditorialPostPolicy : Policy<EditorialPost>
{
    public Task<bool> ViewAny(User user) => EditorialPanel.Current.Store().HasPermission(Subject(user.Id), "posts.view");
    public async Task<bool> View(User user, EditorialPost post) => post.TeamId == EditorialPanel.Current.Id && await ViewAny(user);
    public async Task<bool> Update(User user, EditorialPost post) => user.Id == post.OwnerId && await View(user, post)
        && await EditorialPanel.Current.Store().HasPermission(Subject(user.Id), "posts.update");
}

public sealed class EditorialResource : DotBlaze.Panel.Resources.Resource<EditorialPost>
{
    public override string Slug => "posts";
    public override string Label => "Posts";
    public override Schema Form(Schema schema) => schema.Components(TextInput.Make("Title").Required().MaxLength(255));
    public override Schema Infolist(Schema schema) => schema.Components(TextEntry.Make("Title"));
    public override Table<EditorialPost> Table(Table<EditorialPost> table) => table.Columns(TextColumn.Make("Title").Searchable());
    protected override System.Linq.Expressions.Expression<Func<EditorialPost, bool>> GlobalSearch(string term) =>
        p => p.Title.Contains(term);
    protected override string GlobalSearchTitle(EditorialPost post) => post.Title;
    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration>
    {
        ["index"] = Page.Route<EditorialIndex>("/"),
        ["view"] = Page.Route<EditorialView>("/{record}"),
        ["edit"] = Page.Route<EditorialEdit>("/{record}/edit")
    };
}

public sealed class EditorialIndex : ListRecords<EditorialResource>;
public sealed class EditorialView : ViewRecord<EditorialResource>;
public sealed class EditorialEdit : EditRecord<EditorialResource>;
