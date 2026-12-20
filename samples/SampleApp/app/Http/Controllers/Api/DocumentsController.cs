using DotBlaze.Document;
using DotBlaze.OpenApi;
using DotBlaze.ActivityLog;
using DotBlaze.Automation;
using DotBlaze.Workflow;
using Microsoft.AspNetCore.Mvc;
using SampleApp.Editorial;
using SampleApp.Models;

namespace SampleApp.Controllers.Api;

[Migration("2026_12_22_000006_api_receipts")]
public sealed class ReceiptMigration : Migration
{
    public override void Up() => Idempotency.CreateTable();
    public override void Down() => Schema.DropIfExists("api_receipts");
}

public sealed class DocumentReplay : IRouteMiddleware
{
    public Task Handle(HttpContext context, Func<Task> next) => new Idempotency(async http =>
    {
        if (!long.TryParse(http.Request.RouteValues["teamId"]?.ToString(), out var id) ||
            await DocumentsController.Resolve(id) == null) return null;
        return (EditorialTeam.Scope(id), Auth.Id()!.ToString()!);
    }).Handle(context, next);
}

public sealed record Submission(string Key, string Category, long Amount, byte[] Attachment);

public class DocumentsController : BaseController
{
    internal static async Task<Documents?> Resolve(long teamId)
    {
        if (Auth.User<User>() is not { EmailVerifiedAt: not null } user ||
            await EditorialTeam.Query().AsNoTracking().Find(teamId) is not { } team || !team.Includes(user.Id)) return null;
        return For(team, user);
    }

    internal static Documents For(EditorialTeam team, User user) => new(EditorialTeam.Scope(team.Id),
        EditorialTeam.Subject(user.Id), () => team.Store().HasPermission(EditorialTeam.Subject(user.Id), "documents.review"), Storage.Disk("local"),
        onDecision: async item =>
        {
            var scope = EditorialTeam.Scope(team.Id);
            await new Activity(scope, EditorialTeam.Subject(user.Id)).Record("document", item.Subject, "document.decided",
                new Dictionary<string, Change> { ["stage"] = new("review", item.Stage) });
            var triggers = new Triggers<WorkItem>();
            triggers.Register("document.decided", async (id, value) =>
            {
                var builder = Rules(team, user);
                if ((await builder.Read()).Overridden) return await builder.Run(id, value);
                return await new Recipe<WorkItem>(scope, Actions(team)["notify"]).Run(id, value);
            });
            await triggers.Fire("document.decided", item.Subject, item);
        });

    internal static Builder<WorkItem> Rules(EditorialTeam team, User user) =>
        new(EditorialTeam.Scope(team.Id), "decision", Actions(team), () => Task.FromResult(team.AdminId == user.Id));

    internal static Dictionary<string, Step<WorkItem>> Actions(EditorialTeam team)
    {
        Step<WorkItem> Notify(string name, string stage) => new(name, w => w.Stage == stage, async w =>
        {
            var applicant = new[] { team.AdminId, team.EditorId, team.ReviewerId }.SingleOrDefault(id => EditorialTeam.Subject(id) == w.Applicant);
            if (applicant != 0 && await UserModel(applicant) is { } owner)
                await owner.Notify(new DecisionNotice(team.Id, stage));
        });
        return new()
        {
            ["notify"] = Notify("notify", "approved"),
            ["return"] = Notify("return", "returned"),
            ["reject"] = Notify("reject", "rejected")
        };
    }

    static Task<User?> UserModel(long id) => Models.User.Query().Find(id);

    sealed class DecisionNotice(long team, string stage) : Notification
    {
        public override string[] Via(object notifiable) => ["database"];
        public override object ToArray(object notifiable) => new { title = "Document " + stage, url = $"/editorial/{team}/operations" };
    }

    [Contract("""{"type":"object","required":["subject"],"properties":{"subject":{"type":"string"}}}""",
        """{"type":"object","required":["key","category","amount","attachment"],"properties":{"key":{"type":"string"},"category":{"type":"string"},"amount":{"type":"integer","minimum":0},"attachment":{"type":"string","format":"byte"}}}""",
        ValidationError = """{"type":"object","required":["error"],"properties":{"error":{"type":"string"}}}""")]
    [RequestSizeLimit(1500000)]
    public async Task<IActionResult> Submit(long teamId, [FromBody] Submission? input)
    {
        if (await Resolve(teamId) is not { } documents) return StatusCode(403);
        if (input?.Attachment is not { Length: > 0 and <= 1000000 } || input.Amount < 0 ||
            string.IsNullOrWhiteSpace(input.Key) || input.Key.Length > 96 || string.IsNullOrWhiteSpace(input.Category) ||
            input.Category.Length > 80 || input.Category.Any(char.IsControl)) return UnprocessableEntity(new { error = "Invalid submission" });
        return Json(new { subject = await documents.Submit(input.Key, input.Category, input.Amount, new MemoryStream(input.Attachment)) });
    }

    [Contract("""{"type":"object","properties":{"data":{"type":"array","items":{"type":"object"}}}}""")]
    public async Task<IActionResult> Index(long teamId)
    {
        if (await Resolve(teamId) is not { } documents) return StatusCode(403);
        return Json(new ApiResource<Revision>(r => new { r.Subject, r.DocumentKey, r.Stage }).Many(await documents.List()));
    }

    [Contract("""{"type":"object","properties":{"data":{"type":"array","items":{"type":"object"}}}}""")]
    public async Task<IActionResult> Details(long teamId)
    {
        if (await Resolve(teamId) is not { } documents) return StatusCode(403);
        return Json(new ApiResource<Revision>(r => new { r.Subject, r.DocumentKey, r.Stage, r.Amount, r.Category, r.Published }).Many(await documents.List()));
    }
}
