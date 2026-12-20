using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Readers;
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
        var spec = await app.Run(async () =>
        {
            var output = new StringWriter();
            Assert.Equal(0, await Artisan.Call("openapi:json", output));
            var document = new OpenApiStringReader().Read(output.ToString(), out var diagnostic);
            Assert.Empty(diagnostic.Errors);
            Assert.Equal("3.0.3", JsonDocument.Parse(output.ToString()).RootElement.GetProperty("openapi").GetString());
            return document;
        });
        var operations = spec.Paths["/api/v1/teams/{teamId}/documents"].Operations;
        async Task CheckResponse(HttpResponseMessage result, HttpStatusCode expected)
        {
            Assert.Equal(expected, result.StatusCode);
            var method = result.RequestMessage!.Method == HttpMethod.Post ? OperationType.Post : OperationType.Get;
            var operation = operations[method];
            Assert.Equal("bearer", Assert.Single(Assert.Single(operation.Security).Keys).Reference.Id);
            var response = operation.Responses[((int)expected).ToString()];
            var payload = await result.Content.ReadAsStringAsync();
            Assert.Equal("application/json", result.Content.Headers.ContentType?.MediaType);
            var schema = response.Content["application/json"].Schema;
            Assert.Equal("object", schema.Type);
            using var body = JsonDocument.Parse(payload);
            foreach (var name in schema.Required) Assert.True(body.RootElement.TryGetProperty(name, out _));
            foreach (var field in body.RootElement.EnumerateObject())
            {
                var type = schema.Properties[field.Name].Type;
                Assert.Equal(type, field.Value.ValueKind.ToString().ToLowerInvariant());
            }
        }
        await CheckResponse(await Post(-1), HttpStatusCode.UnprocessableEntity);
        var parallel = await Task.WhenAll(Post(123), Post(123));
        var created = parallel[0].EnsureSuccessStatusCode();
        parallel[1].EnsureSuccessStatusCode();
        await CheckResponse(created, HttpStatusCode.OK);
        Assert.Equal(await created.Content.ReadAsStringAsync(), await parallel[1].Content.ReadAsStringAsync());
        var json = await created.Content.ReadAsStringAsync();
        Assert.Equal(json, await (await Post(123)).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(456)).StatusCode);
        var subject = JsonDocument.Parse(json).RootElement.GetProperty("subject").GetString()!;
        Assert.DoesNotContain("amount", await author.GetStringAsync(route));
        Assert.Contains("amount", await author.GetStringAsync(route.Replace("/v1/", "/v2/")));
        outsider.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        await CheckResponse(await outsider.GetAsync(route), HttpStatusCode.Forbidden);
        Assert.Equal(HttpStatusCode.NotFound, (await author.GetAsync(route.Replace("/v1/", "/v3/"))).StatusCode);
        var guest = app.Browser();
        guest.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        await CheckResponse(await guest.GetAsync(route), HttpStatusCode.Unauthorized);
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
        var oldTeam = await LiveDriver.Find(reviewer, path, "panel::operations");
        Assert.Equal(HttpStatusCode.Forbidden, (await oldTeam.Call("ConfigurePlugin", "planner", false)).StatusCode);
        (await stale.Call("ConfigurePlugin", "planner", false)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await oldTeam.Set(new { Title = "denied" }, ("AddCard", []))).StatusCode);
        (await stale.Call("ConfigurePlugin", "planner", true)).EnsureSuccessStatusCode();
        var oldPlanner = await LiveDriver.Find(reviewer, path, "panel::operations");
        (await page.Call("TogglePlanner")).EnsureSuccessStatusCode();
        Assert.DoesNotContain("Collect", page.Html);
        Assert.Equal(HttpStatusCode.Forbidden, (await oldPlanner.Set(new { Title = "denied" }, ("AddCard", []))).StatusCode);
        var assistant = await LiveDriver.Find(reviewer, path, "panel::operations");
        (await assistant.Set(new { Question = "PO-1" }, ("Ask", []))).EnsureSuccessStatusCode();
        Assert.Contains("#revision-" + subject, assistant.Html);
        (await assistant.Call("PrepareDraft")).EnsureSuccessStatusCode();
        await app.Run(async () => await (await EditorialTeam.FindOrFail(team)).Store().RevokeRole(EditorialTeam.Subject(c), "reviewer", 5));
        Assert.Equal(HttpStatusCode.Forbidden, (await assistant.Call("ConfirmDraft")).StatusCode);
        await app.Run(async () =>
        {
            var audit = Assert.Single(await DotBlaze.ActivityLog.Activity.History(EditorialTeam.Scope(team), "assistant", EditorialTeam.Subject(c)));
            Assert.Equal("assistant.asked", audit.ActionName);
            Assert.DoesNotContain("PO-1", audit.ChangesJson);
            Assert.False(await DB.Table("app_settings").Where("scope_key", $"team:{team}:reviewer:{c}").Where("setting_key", "assistant.latest").Exists());
        });
        await app.Run(() => DB.Table("editorial_teams").Where("id", team).Update(new { editor_id = a }));
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(123)).StatusCode);
        await app.Run(async () =>
        {
            Assert.Single(await DotBlaze.ActivityLog.Activity.History(EditorialTeam.Scope(team), "document", subject));
            Assert.Equal(1L, await DB.Table("automation_steps").Where("event_id", subject).Count());
            Assert.Equal(1L, await DB.Table("document_versions").Where("tenant", EditorialTeam.Scope(team)).Count());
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
            var second = await For("second", false).Submit("A", "Books", 50, new MemoryStream([3]));
            Assert.Equal("second", Assert.Single(await reviewer.Page(0, 1)).OwnerKey);
            Assert.Equal("user", Assert.Single(await reviewer.Page(1, 1)).OwnerKey);
            Assert.Equal(key, (await reviewer.Previous(later))!.Subject);
            Assert.Null(await reviewer.Previous(second));
            await Assert.ThrowsAsync<AuthorizationException>(() => For("second", false).Previous(later));
            Assert.Equal(second, Assert.Single(await reviewer.ReportRows("review", "category", "Books")).Subject);
            Assert.Empty(await For("other", false).ReportRows("history", "document", "A"));
            await using var input = await reviewer.Download(key);
            Assert.Equal(1, input.ReadByte());
            await Assert.ThrowsAsync<AuthorizationException>(() => reviewer.Restore(key));
            var restored = await author.Restore(key);
            Assert.NotEqual(key, restored);
            Assert.Equal(later, (await author.Previous(restored))!.Subject);
            Assert.Equal(key, Assert.Single(await author.List(), x => x.Published == 1).Subject);
            await using var copy = await author.Download(restored);
            Assert.Equal(1, copy.ReadByte());
            await Assert.ThrowsAsync<AuthorizationException>(() => For("second", false).Download(restored));
            await Assert.ThrowsAsync<AuthorizationException>(() => For("user", true, "two").Restore(restored));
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
            await billing.Reconcile(payment with { Customer = "multi", Subscription = "one" });
            await billing.Reconcile(payment with { Customer = "multi", Subscription = "two" });
            await billing.Reconcile(payment with { Customer = "multi", Subscription = "two", Status = "cancelled", Sequence = 3 });
            Assert.True(await billing.Active("multi"));
            Assert.True(await billing.Active("multi", "one"));
            Assert.False(await billing.Active("multi", "two"));
            Assert.False(await billing.Active("customer"));
        });
    }

    [Fact]
    public async Task Formats_preserve_the_same_total_and_literal_cells()
    {
        var filtered = new Dataset<int>(() => Task.FromResult(Enumerable.Range(1, 10001)),
            new() { ["id"] = x => x.ToString() }, x => x);
        Assert.Equal(10001m, Assert.Single(await filtered.Pivot(new("id", "10001"))).Value);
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
        Assert.True(OperationsComponent.ValidAccent("#ffffff", true));
        Assert.False(OperationsComponent.ValidAccent("#ffffff", false));
        Assert.False(OperationsComponent.ValidAccent("#a;test", true));
        Assert.Throws<ArgumentException>(() => Planner.Change([], new("a", "Task", "Done", "a", default, default, null), 0));
    }
}
