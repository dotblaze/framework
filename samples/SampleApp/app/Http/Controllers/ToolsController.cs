using DotBlaze.ActivityLog;
using DotBlaze.DataGrid;
using DotBlaze.FormBuilder;
using DotBlaze.Settings;
using DotBlaze.Workflow;
using Microsoft.AspNetCore.Mvc;
using SampleApp.Editorial;
using SampleApp.Models;
using Form = DotBlaze.FormBuilder.Form;

namespace SampleApp.Controllers;

[Migration("2026_12_24_000002_editorial_inbox")]
public sealed class InboxMigration : Migration
{
    public override void Up() => Schema.Create("editorial_inbox", t =>
    {
        t.Id(); t.BigInteger("team_id"); t.BigInteger("author_id"); t.String("answer_key", 32).Unique();
        t.BigInteger("revision"); t.String("note", 200).Nullable();
        t.Index("team_id", "id");
    });
    public override void Down() => Schema.DropIfExists("editorial_inbox");
}

public sealed record SchemaInput(Field[] Fields, long Revision);
public sealed record AnswerInput(Dictionary<string, string> Values, long Revision);
public sealed record RuleInput(string[] Steps, long Revision, string? Simulate);
public sealed class InboxRow
{
    public long Id { get; set; }
    public long Revision { get; set; }
    public string AnswerKey { get; set; } = "";
    public string? Note { get; set; }
}

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(150000)]
public partial class ToolsController : BaseController
{
    sealed record Access(EditorialTeam Team, User Member, bool Review)
    {
        public bool Admin => Member.Id == Team.AdminId;
        public Form Form => new(EditorialTeam.Scope(Team.Id), "request");
        public TableQuery Rows() => DB.Table("editorial_inbox").Where("team_id", Team.Id);
        public Task Audit(string action) => new Activity(EditorialTeam.Scope(Team.Id), EditorialTeam.Subject(Member.Id))
            .Record("tools", "inbox", action, new Dictionary<string, Change>());
        public Grid<InboxRow> Grid() => Review ? new(
            async (start, size) => await Rows().OrderBy("id").Offset(start).Limit(size).Get<InboxRow>(),
            new Dictionary<string, Func<string, bool>> { ["note"] = s => s.Length <= 200 },
            async edit => await Rows().Where("id", edit.Id).Where("revision", edit.Revision)
                .Update(new { note = edit.Values["note"], revision = checked(edit.Revision + 1) }) == 1)
            : throw new AuthorizationException();
    }

    static async Task<Access> Resolve(long id)
    {
        var member = Auth.User<User>() ?? throw new AuthorizationException();
        var team = await EditorialTeam.Query().AsNoTracking().Find(id) ?? throw new AuthorizationException();
        if (!team.Includes(member.Id)) throw new AuthorizationException();
        return new(team, member, await team.Store().HasPermission(EditorialTeam.Subject(member.Id), "documents.review"));
    }

    public IActionResult Module(string module) => module is "form.js" or "grid.js" or "automation.js"
        ? File(typeof(ToolsController).Assembly.GetManifestResourceStream("tools." + module)!, "text/javascript")
        : NotFound();

    public async Task<IActionResult> Show(long teamId)
    {
        await Resolve(teamId);
        return View("tools", teamId);
    }

    public async Task<IActionResult> Schema(long teamId)
    {
        var access = await Resolve(teamId);
        var schema = await access.Form.Read();
        var rules = access.Admin ? await Api.DocumentsController.Rules(access.Team, access.Member).Read() : null;
        return Json(new { fields = schema.Value, schema.Revision, access.Admin, access.Review,
            members = new[] { access.Team.AdminId, access.Team.EditorId, access.Team.ReviewerId },
            discussion = await Discussion(access).Read(),
            count = access.Review ? await access.Rows().Count() : 0, rules });
    }

    async Task<IActionResult> Write(Access access, string action, Func<Task> save)
    {
        try
        {
            await DB.Transaction(async () => { await save(); await access.Audit(action); });
            return Json(new { saved = true });
        }
        catch (StaleSettingException) { return Conflict(); }
        catch (ArgumentException) { return UnprocessableEntity(); }
    }

    public async Task<IActionResult> Publish(long teamId, [FromBody] SchemaInput? input)
    {
        var access = await Resolve(teamId);
        if (!access.Admin) throw new AuthorizationException();
        if (!ModelState.IsValid || input?.Fields is not { Length: > 0 }) return UnprocessableEntity();
        return await Write(access, "form.published", () => access.Form.Publish(input.Fields, input.Revision));
    }

    public async Task<IActionResult> Submit(long teamId, [FromBody] AnswerInput? input)
    {
        var access = await Resolve(teamId);
        if (!ModelState.IsValid || input?.Values == null) return UnprocessableEntity();
        var key = "";
        var result = await Write(access, "answer.created", async () =>
        {
            key = (await access.Form.Store(input.Revision, input.Values)).ToString("N");
            await DB.Table("editorial_inbox").Insert(new { team_id = teamId, author_id = access.Member.Id, answer_key = key, revision = 1L });
        });
        return result is JsonResult ? Json(new { id = key }) : result;
    }

    public async Task<IActionResult> Answer(long teamId, string id)
    {
        var access = await Resolve(teamId);
        var rows = access.Rows();
        if (!access.Review) rows.Where("author_id", access.Member.Id);
        if (!Guid.TryParseExact(id, "N", out var key) || !await rows.Where("answer_key", id).Exists() ||
            await access.Form.Find(key) is not { } answer) return NotFound();
        return Json(new { answer, fields = (await access.Form.Read(answer.Revision)).Value });
    }

    public async Task<IActionResult> Window(long teamId, int start, int size)
    {
        var access = await Resolve(teamId);
        if (start < 0 || size is < 1 or > 200) return UnprocessableEntity();
        return Json((await access.Grid().Window(start, size)).Select(r => new
            { r.Id, r.Revision, values = new { answer = r.AnswerKey, note = r.Note } }));
    }

    public async Task<IActionResult> Paste(long teamId, [FromBody] Edit[]? input)
    {
        var access = await Resolve(teamId);
        if (!ModelState.IsValid || input == null || input.Any(e => e == null || e.Revision is < 1 or long.MaxValue)) return UnprocessableEntity();
        var grid = access.Grid();
        try { return await Write(access, "notes.updated", () => grid.Paste(input)); }
        catch (RowConflictException e) { return Conflict(new { e.RowId }); }
    }

    public async Task<IActionResult> Rules(long teamId, [FromBody] RuleInput? input)
    {
        var access = await Resolve(teamId);
        if (!access.Admin) throw new AuthorizationException();
        if (!ModelState.IsValid || input?.Steps == null) return UnprocessableEntity();
        var builder = Api.DocumentsController.Rules(access.Team, access.Member);
        if (input.Simulate == null)
            return await Write(access, "rules.published", () => builder.Publish(input.Steps, input.Revision));
        if (input.Simulate is not ("approved" or "returned" or "rejected")) return UnprocessableEntity();
        try { return Json(await builder.Simulate(input.Steps, new WorkItem { Stage = input.Simulate })); }
        catch (ArgumentException) { return UnprocessableEntity(); }
    }
}
