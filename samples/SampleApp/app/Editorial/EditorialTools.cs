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
    static readonly Dictionary<string, string> Defaults = Load("en"), Indonesian = Load("id");
    static Dictionary<string, string> Load(string locale) =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "lang", $"operations.{locale}.json")))!;

    internal static DotBlaze.Panel.Operations.Workspace Resolve(EditorialTeam team, User user)
    {
        var scope = Scope(team.Id);
        var actor = Subject(user.Id);
        var documents = Controllers.Api.DocumentsController.For(team, user);
        Task<bool> MayReview() => team.Store().HasPermission(actor, "documents.review");
        var catalog = new Catalog("id.team." + team.Id, Defaults, Indonesian);
        Task Audit(string action) => new Activity(scope, actor).Record("assistant", actor, action, new Dictionary<string, Change>());
        // The sample uses a local extractive summary. Hosts can supply Reader.WithAgent instead.
        var reader = new Reader(scope, async () => await RateLimiter.Hit("assistant:" + scope + ":" + actor) <= 10,
            async query => (await documents.Page(0, 50)).Where(r => r.DocumentKey.Contains(query, StringComparison.OrdinalIgnoreCase))
                .Select(r => new Source(scope, r.DocumentKey, $"/editorial/{team.Id}/operations#revision-{r.Subject}")),
            prompt => Task.FromResult(string.Join(", ", System.Text.Json.JsonSerializer.Deserialize<string[]>(prompt.Split('\n').Last())!)));
        async Task<AssistantResult> Search(string query)
        {
            var summary = await reader.Ask(query);
            await DB.Transaction(() => Audit("assistant.asked"));
            return new(summary.Text, summary.Links);
        }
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
            MissingLabels = catalog.Missing.ToArray(),
            Labels = catalog.Keys.ToDictionary(key => key, catalog.Entry),
            TranslationAudit = key => new Activity(scope, actor).Record("translation", key, "translation.changed", new Dictionary<string, Change>()),
            Heading = catalog.Entry("queue"),
            ToolsPath = Config.Get<string>("app.env") is "Development" or "Testing" ? $"/_tools/{team.Id}" : null,
            SupportPath = Config.Get<string>("app.env") is "Development" or "Testing" ? $"/_support/{team.Id}" : null,
            MayConfigure = () => Task.FromResult(team.AdminId == user.Id),
            Assistant = new(async query => (await Search(query)).Text,
                async text => (await drafts.Prepare(text)).Id, drafts.Confirm) { Search = Search }
        };
    }
}
