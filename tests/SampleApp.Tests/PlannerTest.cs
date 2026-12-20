using DotBlaze;
using SampleApp.Editorial;
using SampleApp.Models;
using Microsoft.Extensions.DependencyInjection;
using DotBlaze.Panel.Operations;
using DotBlaze.Report;
using DotBlaze.Settings;

namespace SampleApp.Tests;

[Collection("app")]
public class PlannerTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Legacy_cards_are_migrated_once_and_filtered_in_the_database() => app.Run(async () =>
    {
        var day = new DateOnly(2026, 11, 1);
        var root = new Card("a", "Root", "Doing", null, day, day, null);
        var child = new Card("b", "Child", "Doing", "a", day.AddDays(1), day.AddDays(2), "a");
        var items = new[] { root, child };
        await new Setting<Card[]>("operations.cards", [], scope: "legacy").Set(items, 0);
        var store = new PlannerStore("legacy");
        Assert.Equal(1, await store.Revision());
        Assert.Equal(1, await store.Revision());
        Assert.Equal(root, Assert.Single(await store.Branch(null)));
        Assert.Equal(child, Assert.Single(await store.Branch("a")));
        Assert.Equal(child, Assert.Single(await store.Lane("Doing", 1, 1)));
        Assert.Empty(await store.Lane("Done", 0, 20));
        Assert.Equal(root, Assert.Single(await store.Period(day, day)));
        Assert.Equal(2, (await store.Search("Child")).Length);
        Assert.Empty(await new PlannerStore("other").Search("Child"));
        Assert.Throws<ArgumentException>(() => Planner.Change(items, root with { Parent = "b" }, 0));
        Assert.Throws<ArgumentException>(() => Planner.Change(items, root with { Parent = "foreign" }, 0));
        Assert.Throws<ArgumentException>(() => Planner.Change(items, child with { Start = day.AddDays(-1) }, 1));
        Assert.Throws<ArgumentException>(() => Planner.Change(items, root with { After = "b" }, 0));
        await store.Save(Planner.Change(items, child with { Lane = "Done" }, 0), 1);
        await Assert.ThrowsAsync<StaleSettingException>(() => store.Save(items, 1));
        Assert.Equal(2, (await store.All()).Length);
        Assert.Equal("b", Assert.Single(await store.Lane("Done", 0, 20)).Id);
    });

    [Fact]
    public Task Resource_board_rechecks_permissions_and_revision() => app.Run(async () =>
    {
        var row = new BoardItem("1", "Order", "Open", 1);
        var allow = false;
        var board = new ResourceBoard<BoardItem>(["Open", "Closed"],
            (lane, offset, size) => Task.FromResult<IEnumerable<BoardItem>>([row]), item => item,
            id => Task.FromResult(row), (_, _) => Task.FromResult(allow),
            (_, revision, lane, _) => { row = row with { Lane = lane, Revision = revision + 1 }; return Task.FromResult(true); });
        await Assert.ThrowsAsync<AuthorizationException>(() => board.Move("1", 1, "Closed", 0));
        Assert.Single(await board.Page("Open", 0, 20));
        allow = true;
        await board.Move("1", 1, "Closed", 0);
        await Assert.ThrowsAsync<StaleSettingException>(() => board.Move("1", 1, "Open", 0));
        Assert.Empty(await board.Page("Open", 0, 20));
        Assert.Single(await board.Page("Closed", 0, 20));
    });

    [Fact]
    public Task Invalid_personal_layout_can_be_replaced_without_losing_revision() => app.Run(async () =>
    {
        var saved = new Setting<string>("layout", "default", x => x == "default", "broken");
        await new Setting<string>("layout", "", scope: "broken").Set("invalid", 0);
        await Assert.ThrowsAsync<InvalidOperationException>(() => saved.Read());
        var recovered = await saved.Read(recoverInvalid: true);
        Assert.Equal(new SettingValue<string>("default", 1, false), recovered);
        await saved.Reset(recovered.Revision);
        Assert.Equal(2, (await saved.Read()).Revision);
    });

    [Fact]
    public async Task Pivot_counts_null_groups_and_rejects_oversized_matrices()
    {
        var data = new Dataset<int>(() => Task.FromResult<IEnumerable<int>>([1, 2, 3]),
            new() { ["row"] = i => i == 1 ? null : "group", ["column"] = i => (i % 2).ToString() }, i => i);
        var count = await data.Pivot(new("row", Measure: "count"));
        Assert.Equal(1, count.Single(c => c.Row == "").Value);
        Assert.Equal(2, count.Single(c => c.Row == "group").Value);
        Assert.Equal(5, (await data.Pivot(new("row"))).Single(c => c.Row == "group").Value);
        await Assert.ThrowsAsync<InvalidOperationException>(() => data.Pivot(new("row"), "column", 3));
    }
}

[Collection("app")]
public class ReportWorkerTest(QueuedBlogApp app) : IClassFixture<QueuedBlogApp>
{
    [Fact]
    public async Task Worker_does_not_publish_after_membership_is_revoked()
    {
        var author = await app.SignUp("report@planner.test");
        await app.SignUp("owner@planner.test");
        await app.SignUp("reviewer@planner.test");
        Task<long> Id(string name) => app.Run(async () => (await User.Where(u => u.Email == name + "@planner.test").FirstOrFail()).Id);
        var (a, b, c) = (await Id("owner"), await Id("report"), await Id("reviewer"));
        var team = (await app.Run(() => EditorialTeam.Seed("Reports", a, b, c))).TeamId;
        var page = await LiveDriver.Find(author, $"/editorial/{team}/operations", "panel::operations");
        var worker = app.Services.GetRequiredService<Worker>();
        async Task<string> Queue()
        {
            (await page.Call("QueueReport")).EnsureSuccessStatusCode();
            return "ops.report." + page.Data["ReportTicket"]!.GetValue<string>();
        }
        Task<bool> Has(string key) => app.Run(() => Cache.Store("database").Has(key));
        (await page.Call("SaveReport")).EnsureSuccessStatusCode();
        await app.Run(() => ReportJob.ScheduleSaved("editorial", team.ToString(), b.ToString()));
        Assert.True(await worker.RunNext("default"));
        var scheduled = await LiveDriver.Find(author, $"/editorial/{team}/operations", "panel::operations");
        Assert.True(await Has("ops.report." + scheduled.Data["ReportTicket"]!.GetValue<string>() + ".result"));
        var first = await Queue();
        Assert.True(await Has(first));
        Assert.True(await worker.RunNext("default"));
        Assert.True(await Has(first + ".result"));
        await app.Run(async () =>
        {
            var cache = Cache.Store("database");
            var request = (await cache.Get<System.Text.Json.Nodes.JsonObject>(first))!;
            request["expires"] = DateTimeOffset.UtcNow.AddSeconds(-1);
            await cache.Put(first, request);
        });
        (await page.Call("CollectReport")).EnsureSuccessStatusCode();
        Assert.Contains("Report expired", page.Html);
        var cancelled = await Queue();
        (await page.Call("CancelReport")).EnsureSuccessStatusCode();
        Assert.False(await Has(cancelled));
        Assert.True(await worker.RunNext("default"));
        Assert.False(await Has(cancelled + ".result"));
        var second = await Queue();
        await app.Run(() => DB.Table("editorial_teams").Where("id", team).Update(new { editor_id = a }));
        Assert.True(await worker.RunNext("default"));
        Assert.False(await Has(second + ".result"));
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await page.Call("CollectReport")).StatusCode);
    }
}
