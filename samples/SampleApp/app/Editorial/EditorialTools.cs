using DotBlaze.ActivityLog;
using DotBlaze.AI.Panel;
using DotBlaze.Panel.Operations;
using DotBlaze.LocalizationManager;
using DotBlaze.Settings;
using SampleApp.Models;
using static SampleApp.Editorial.EditorialTeam;

namespace SampleApp.Editorial;

internal static class EditorialTools
{
    internal static DotBlaze.Panel.Operations.Workspace Resolve(EditorialTeam team, User user)
    {
        var scope = Scope(team.Id);
        var actor = Subject(user.Id);
        var documents = Controllers.Api.DocumentsController.For(team, user);
        Task<bool> MayReview() => team.Store().HasPermission(actor, "documents.review");
        var catalog = new Catalog("id.team." + team.Id, new Dictionary<string, string> { ["queue"] = "Approval queue" },
            new Dictionary<string, string> { ["queue"] = "Antrean persetujuan" });
        Task Audit(string action) => new Activity(scope, actor).Record("assistant", actor, action, new Dictionary<string, Change>());
        // The sample uses a local extractive summary. Hosts can supply Reader.WithAgent instead.
        var reader = new Reader(scope, async () => await RateLimiter.Hit("assistant:" + scope + ":" + actor) <= 10,
            async query => (await documents.List()).Where(r => r.DocumentKey.Contains(query, StringComparison.OrdinalIgnoreCase))
                .Select(r => new Source(scope, r.DocumentKey, $"/editorial/{team.Id}/operations")),
            prompt => Task.FromResult(string.Join(", ", System.Text.Json.JsonSerializer.Deserialize<string[]>(prompt.Split('\n').Last())!)));
        var drafts = new Drafts(scope, actor, MayReview, text => DB.Transaction(async () =>
        {
            var draft = new Setting<string>("assistant.latest", "", scope: $"team:{team.Id}:reviewer:{user.Id}");
            await draft.Set(text, (await draft.Read()).Revision);
            await Audit("draft.confirmed");
        }));
        return new(scope, actor, documents, MayReview)
        {
            Widgets = [new DashboardWidget("pending", MayReview, async () =>
                new Microsoft.AspNetCore.Html.HtmlString($"<p>Awaiting review: {(await documents.List("review")).Count}</p>"))],
            Heading = catalog.Entry("queue"),
            SupportPath = Config.Get<string>("app.env") is "Development" or "Testing" ? $"/_support/{team.Id}" : null,
            MayConfigure = () => Task.FromResult(team.AdminId == user.Id),
            Assistant = new(async query =>
            {
                var summary = await reader.Ask(query);
                await DB.Transaction(() => Audit("assistant.asked"));
                return summary.Text;
            }, async text => (await drafts.Prepare(text)).Id, drafts.Confirm)
        };
    }
}
