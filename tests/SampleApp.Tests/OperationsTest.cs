using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DotBlaze;
using DotBlaze.Cashier;
using DotBlaze.Document;
using DotBlaze.Excel;
using DotBlaze.Panel.Operations;
using DotBlaze.Report;
using DotBlaze.Workflow;
using SampleApp.Editorial;
using SampleApp.Models;

namespace SampleApp.Tests;

[Collection("app")]
public sealed partial class OperationsTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Api_replays_authorized_submissions_and_panel_uses_current_revision()
    {
        var author = await app.SignUp("author@ops.test");
        var reviewer = await app.SignUp("review@ops.test");
        var outsider = await app.SignUp("other@ops.test");
        var admin = await app.SignUp("admin@ops.test");
        Task<long> Id(string email) => app.Run(async () => (await User.Where(u => u.Email == email + "@ops.test").FirstOrFail()).Id);
        var (a, b, c) = (await Id("admin"), await Id("author"), await Id("review"));
        var team = (await app.Run(() => EditorialTeam.Seed("Ops", a, b, c))).TeamId;
        var route = $"/api/v1/teams/{team}/documents";
        var token = Regex.Match(await author.GetStringAsync("/posts/create"), "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        author.DefaultRequestHeaders.Add("RequestVerificationToken", token);
        author.DefaultRequestHeaders.Add("Idempotency-Key", "first");
        author.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        Task<HttpResponseMessage> Post(int amount) => author.PostAsJsonAsync(route, new { key = "PO-1", category = "Books", amount, attachment = "YWJj" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(-1)).StatusCode);
        var parallel = await Task.WhenAll(Post(123), Post(123));
        var created = parallel[0].EnsureSuccessStatusCode();
        parallel[1].EnsureSuccessStatusCode();
        Assert.Equal(await created.Content.ReadAsStringAsync(), await parallel[1].Content.ReadAsStringAsync());
        var json = await created.Content.ReadAsStringAsync();
        Assert.Equal(json, await (await Post(123)).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(456)).StatusCode);
        var subject = JsonDocument.Parse(json).RootElement.GetProperty("subject").GetString()!;
        Assert.DoesNotContain("amount", await author.GetStringAsync(route));
        Assert.Contains("amount", await author.GetStringAsync(route.Replace("/v1/", "/v2/")));
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync(route)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await author.GetAsync(route.Replace("/v1/", "/v3/"))).StatusCode);
        var guest = app.Browser();
        guest.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync(route)).StatusCode);
        var path = $"/editorial/{team}/operations";
        var page = await LiveDriver.Find(reviewer, path, "panel::operations");
        var stale = await LiveDriver.Find(admin, path, "panel::operations");
        (await page.Set(new { Reason = "Reviewed" }, ("Decide", [subject, 2, "approve"]))).EnsureSuccessStatusCode();
        Assert.Contains("Total 123", page.Html);
        (await stale.Set(new { Reason = "Late" }, ("Decide", [subject, 2, "reject"]))).EnsureSuccessStatusCode();
        Assert.Contains("already recorded", stale.Html);
        (await page.Set(new { Title = "Collect" }, ("AddCard", []))).EnsureSuccessStatusCode();
        Assert.Contains("Collect", page.Html);
        Assert.DoesNotContain("Collect", await admin.GetStringAsync(path));
        var oldPlanner = await LiveDriver.Find(reviewer, path, "panel::operations");
        (await page.Call("TogglePlanner")).EnsureSuccessStatusCode();
        Assert.DoesNotContain("Collect", page.Html);
        Assert.Equal(HttpStatusCode.Forbidden, (await oldPlanner.Set(new { Title = "denied" }, ("AddCard", []))).StatusCode);
        await app.Run(() => DB.Table("editorial_teams").Where("id", team).Update(new { editor_id = a }));
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(123)).StatusCode);
        await app.Run(async () =>
        {
            Assert.Single(await DotBlaze.ActivityLog.Activity.History(EditorialTeam.Scope(team), "document", subject));
            Assert.Equal(1L, await DB.Table("automation_steps").Where("event_id", subject).Count());
            Assert.Equal(1L, await DB.Table("document_versions").Where("tenant", EditorialTeam.Scope(team)).Count());
            var output = new StringWriter();
            Assert.Equal(0, await Artisan.Call("openapi:json", output));
            Assert.Equal("3.0.3", JsonDocument.Parse(output.ToString()).RootElement.GetProperty("openapi").GetString());
        });
    }

    [Fact]
    public async Task Workflow_binds_files_and_decisions_to_one_revision()
    {
        await app.Run(async () =>
        {
            var disk = Storage.Fake();
            Documents For(string actor, bool can, string tenant = "one") => new(tenant, actor, () => Task.FromResult(can), disk);
            var author = For("user", true);
            var reviewer = For("other", true);
            var key = await author.Submit("A", "Food", 100, new MemoryStream([1]));
            var later = await author.Submit("A", "Food", 200, new MemoryStream([2]));
            await Assert.ThrowsAsync<AuthorizationException>(() => author.Decide(key, 2, "approve", "self"));
            await Assert.ThrowsAsync<AuthorizationException>(() => For("other", false).Download(key));
            await Assert.ThrowsAsync<AuthorizationException>(() => For("other", true, "two").Download(key));
            await Assert.ThrowsAsync<IOException>(() => DB.Transaction(async () =>
            {
                await reviewer.Decide(key, 2, "approve", "rollback");
                throw new IOException();
            }));
            await reviewer.Decide(key, 2, "approve", "ok");
            await Assert.ThrowsAsync<StaleDecision>(() => reviewer.Decide(key, 2, "return", "late"));
            Assert.Equal(key, Assert.Single(await reviewer.List(), r => r.Published == 1).Subject);
            Assert.Equal(later, Assert.Single(await reviewer.List("review")).Subject);
            await using var input = await reviewer.Download(key);
            Assert.Equal(1, input.ReadByte());
        });
    }

    [Fact]
    public async Task Billing_rejects_duplicates_and_late_payments()
    {
        await app.Run(async () =>
        {
            var sandbox = new Sandbox();
            var first = sandbox.Checkout("test", 100);
            var initial = sandbox.Transition("test", "paid");
            Assert.True(await sandbox.Billing.Receive(initial.Payload, initial.Receipt));
            Assert.True(await sandbox.Billing.Active("test"));
            sandbox.Transition("test", "failed", renewal: true);
            await sandbox.Reconcile("test");
            Assert.False(await sandbox.Billing.Active("test"));
            Assert.NotEqual(first.Invoice, sandbox.Checkout("test", 100).Invoice);
            var payment = new Payment("customer", "invoice", 500, 2, "paid");
            var billing = new Billing("sandbox", (data, signature) => signature == "ok" ? new(data[0].ToString(), payment) : null);
            await Assert.ThrowsAsync<AuthorizationException>(() => billing.Receive([1], "bad"));
            Assert.True(await billing.Receive([1], "ok"));
            Assert.False(await billing.Receive([1], "ok"));
            Assert.True(await billing.Active("customer"));
            await billing.Reconcile(payment with { Sequence = 3, Status = "cancelled" });
            await billing.Receive([2], "ok");
            Assert.False(await billing.Active("customer"));
        });
    }

    [Fact]
    public async Task Formats_preserve_the_same_total_and_literal_cells()
    {
        var report = new Dataset<decimal>(() => Task.FromResult<IEnumerable<decimal>>([1.005m, 2m]),
            new() { ["name"] = _ => "=1+1" }, n => n);
        var cells = await report.Pivot(new("name"));
        foreach (var format in new[] { "html", "pdf" })
            Assert.Contains("3.01", Encoding.UTF8.GetString(Renderer.Export(cells, format).Content));
        using var file = new MemoryStream(Renderer.Export(cells, "xlsx").Content);
        var rows = TabularFile.ReadXlsx(file).Rows;
        Assert.Equal("3.01", rows.Last()[2]);
        Assert.Equal("=1+1", rows.First()[0]);
        Assert.Throws<FormatException>(() => TabularFile.ReadXlsx(file, maximumBytes: 10));
        Assert.Throws<ArgumentException>(() => Planner.Change([], new("a", "Task", "Done", "a", default, default, null), 0));
    }
}
