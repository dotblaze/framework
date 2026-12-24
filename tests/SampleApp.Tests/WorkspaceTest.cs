using System.Net;
using DotBlaze;
using DotBlaze.Health;
using DotBlaze.Panel.Contracts;
using DotBlaze.Panel.Teams;
using DotBlaze.Settings;
using DotBlaze.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Models;
using SampleApp.Workspaces;

namespace SampleApp.Tests;

public sealed class TenantProbeJob : Job, IShouldQueue
{
    public required TeamNote Note { get; init; }
    public override async Task Handle()
    {
        if (Note.TenantId != Tenant.Id) throw new InvalidOperationException();
        await Tenant.Put("job", Note.Title);
    }
}

[Collection("app")]
public sealed class WorkspaceTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Settings_reject_stale_writes_and_preserve_committed_cache_on_rollback()
    {
        await app.Run(async () =>
        {
            Setting<int> Limit(string scope) => new("max", 10, n => n is > 0 and <= 100, scope);
            var a = Limit("tenant:1");
            var b = Limit("tenant:2");
            await a.Set(15, 0);
            Assert.Equal(15, (await a.Read()).Value);
            await Assert.ThrowsAsync<StaleSettingException>(() => a.Set(20, 0));
            await Assert.ThrowsAsync<ArgumentException>(() => a.Set(101, 1));
            await Assert.ThrowsAsync<InvalidOperationException>(() => DB.Transaction(async () =>
            {
                await a.Set(20, 1);
                Assert.Equal(20, (await a.Read()).Value);
                throw new InvalidOperationException();
            }));
            Assert.Equal(15, (await a.Read()).Value);
            Assert.Equal(10, (await b.Read()).Value);
            await a.Reset(1);
            Assert.Equal(new SettingValue<int>(10, 2, false), await a.Read());
            await Assert.ThrowsAsync<StaleSettingException>(() => a.Set(30, 1));
        });
    }

    [Fact]
    public async Task Health_routes_and_static_views()
    {
        var client = app.Browser();
        Assert.Contains("live", await client.GetStringAsync("/health/live"));
        Assert.Contains("ready", await client.GetStringAsync("/health/ready"));
        using var unavailable = new BlogApp();
        unavailable.Services.GetRequiredService<HealthChecks>().Add("private-db-service",
            _ => throw new InvalidOperationException("secret detail"));
        var failure = await unavailable.Browser().GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failure.StatusCode);
        Assert.DoesNotContain("private-db-service", await failure.Content.ReadAsStringAsync());
        Assert.DoesNotContain("secret detail", await failure.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await unavailable.Browser().GetAsync("/health/live")).StatusCode);
        Assert.Contains("DotBlaze", await client.GetStringAsync("/about-framework"));
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(new(HttpMethod.Head, "/about-framework"))).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.PostAsync("/about-framework", null)).StatusCode);
        await app.Run(async () =>
        {
            var checks = new HealthChecks()
                .Add("blocked", async token => { await Task.Delay(10000, token); return true; }, TimeSpan.FromMilliseconds(50))
                .Add("optional", _ => Task.FromResult(false), required: false);
            var result = await checks.Run();
            Assert.False(result.Ready);
            Assert.False(result.Results["blocked"]);
            Assert.True((await new HealthChecks().Add("optional", _ => Task.FromResult(false), required: false).Run()).Ready);
        });
    }

    [Fact]
    public async Task Team_invites_binding_ownership_and_stale_tab()
    {
        var admin = await app.SignUp("leader@teams.test");
        var member = await app.SignUp("member@teams.test");
        var stranger = await app.SignUp("stranger@teams.test");
        var manager = await LiveDriver.Find(admin, "/admin/teams", "panel::teams");
        (await manager.Set(new { TeamName = "Studio" }, ("CreateTeam", []))).EnsureSuccessStatusCode();
        var id = await app.Run(async () => (await Team.Where(t => t.Name == "Studio").FirstOrFail()).Id);
        var root = $"/work/{id}";
        (await manager.Set(new Dictionary<string, object?> { ["Email.team" + id] = "member@teams.test" }, ("Invite", [id, 1]))).EnsureSuccessStatusCode();
        var invite = await app.Run(async () => (string)(await DB.Table("team_invitations").Where("team_id", id).Value("invitation"))!);
        var outsider = await LiveDriver.Find(stranger, "/admin/teams", "panel::teams");
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.Call("Accept", id, invite)).StatusCode);
        var receiver = await LiveDriver.Find(member, "/admin/teams", "panel::teams");
        Assert.Contains("Studio", await member.GetStringAsync("/admin/teams"));
        (await receiver.Call("Accept", id, invite)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await receiver.Call("Accept", id, invite)).StatusCode);
        var memberKey = await app.Run(async () => Teams.Key(await User.Where(u => u.Email == "member@teams.test").FirstOrFail()));
        var adminKey = await app.Run(async () => Teams.Key(await User.Where(u => u.Email == "leader@teams.test").FirstOrFail()));
        (await manager.Call("Remove", id, 3, adminKey)).EnsureSuccessStatusCode();
        Assert.Contains("Transfer ownership", manager.Html);
        Assert.Equal(HttpStatusCode.Forbidden, (await receiver.Call("Transfer", id, 3, adminKey)).StatusCode);
        await app.Run(() => Tenant.Run(id, async () =>
        {
            await new TeamNote { Slug = "first", Title = "Scoped note" }.Save();
            var deleted = new TeamNote { Slug = "deleted", Title = "Deleted" };
            await deleted.Save();
            await deleted.Delete();
        }));
        Assert.Contains(root + "/notes/first", await member.GetStringAsync(root + "/notes/first"));
        (await manager.Set(new { TeamName = "Another studio" }, ("CreateTeam", []))).EnsureSuccessStatusCode();
        var another = await app.Run(async () => (await Team.Where(t => t.Name == "Another studio").FirstOrFail()).Id);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/work/{another}/notes/first")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync(root + "/notes/first")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await member.GetAsync(root + "/notes/nope")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await member.GetAsync(root + "/notes/deleted")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await member.GetAsync(root + "/missing")).StatusCode);
        Assert.Equal("/admin/teams", (await member.GetAsync(root + "/manage")).Location());
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync(root + "/missing")).StatusCode);
        var stale = await LiveDriver.Find(admin, $"/teams/{id}/notes/create", "panel::resource-page");
        (await manager.Call("Transfer", id, 3, memberKey)).EnsureSuccessStatusCode();
        (await manager.Call("Remove", id, 4, adminKey)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await stale.Set(new Dictionary<string, object?> { ["Data.Title"] = "Outdated" }, ("Save", []))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(root + "/notes/first")).StatusCode);
        (await receiver.Set(new Dictionary<string, object?> { ["Email.team" + id] = "stranger@teams.test" }, ("Invite", [id, 5]))).EnsureSuccessStatusCode();
        var expired = await app.Run(async () =>
        {
            await DB.Table("team_invitations").Where("team_id", id).Update(new { expires = 1L });
            return (string)(await DB.Table("team_invitations").Where("team_id", id).Value("invitation"))!;
        });
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.Call("Accept", id, expired)).StatusCode);
    }

    [Fact]
    public async Task Queue_model_cache_and_storage_are_scoped_and_worker_clears_context()
    {
        var worker = app.Services.GetRequiredService<Worker>();
        var ids = new List<long>();
        await app.Run(async () =>
        {
            Storage.Fake("local");
            Assert.Throws<AuthorizationException>(() => Tenant.Id);
            var bothStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int started = 0;
            await Task.WhenAll(new[] { 12L, 13L }.Select(id => Tenant.Run(id, async () =>
            {
                if (Interlocked.Increment(ref started) == 2) bothStarted.SetResult();
                await bothStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
                Assert.Equal(id, Tenant.Id);
            })));
            Assert.Null(Tenant.Current);
            foreach (var title in new[] { "Alpha", "Beta" })
            {
                var team = new Team { Name = title, OwnerKey = "user:n:1" };
                await team.Save();
                ids.Add(team.Id);
                await Tenant.Run(team.Id, async () =>
                {
                    var note = new TeamNote { Title = title, Slug = "same" };
                    await note.Save();
                    Assert.Equal(1, await TeamNote.Query().Count());
                    Assert.Null(await Tenant.Get<string>("name"));
                    await Tenant.Put("name", title);
                    Assert.False(await Tenant.Disk("local").Exists("doc.txt"));
                    await Tenant.Disk("local").Put("doc.txt", title);
                    await new TenantProbeJob { Note = note }.Dispatch().OnConnection("database").OnQueue("workspace");
                });
                Assert.Null(Tenant.Current);
            }
            await Tenant.Run(ids[0], async () =>
            {
                Assert.Equal("Alpha", await Tenant.Disk("local").Get("doc.txt"));
                Assert.Equal("Alpha", await Tenant.Get<string>("name"));
                await Assert.ThrowsAsync<ArgumentException>(() => Tenant.Disk("local").Get("../doc.txt"));
                var disk = Tenant.Disk("local");
                await disk.Copy("doc.txt", "sub/copy.txt");
                Assert.Equal(["doc.txt", "sub/copy.txt"], await disk.AllFiles());
                Assert.Equal(["sub"], await disk.AllDirectories());
                await disk.Move("sub/copy.txt", "sub/moved.txt");
                await disk.Append("sub/moved.txt", "more");
                Assert.Equal("Alpha\nmore", await disk.Get("sub/moved.txt"));
                await Assert.ThrowsAsync<ArgumentException>(() => disk.Copy("doc.txt", $"../{ids[1]}/doc.txt"));
                await Assert.ThrowsAsync<ArgumentException>(() => disk.DeleteDirectory(""));
                await Assert.ThrowsAsync<ArgumentException>(() => disk.DeleteDirectory($"../{ids[1]}"));
                await disk.DeleteDirectory("sub");
                Assert.Equal(["doc.txt"], await disk.AllFiles());
                await Assert.ThrowsAsync<AuthorizationException>(() => new TeamNote { TenantId = ids[1], Title = "Forbidden", Slug = "other" }.Save());
            });
        });
        foreach (var id in ids)
        {
            Assert.True(await worker.RunNext("workspace", "database"));
            await app.Run(async () =>
            {
                Assert.Null(Tenant.Current);
                await Tenant.Run(id, async () => Assert.Equal(id == ids[0] ? "Alpha" : "Beta", await Tenant.Get<string>("job")));
            });
        }
    }

    [Fact]
    public async Task Saved_views_are_private_and_support_default_duplicate_and_reset()
    {
        var owner = await app.SignUp("views@teams.test");
        var other = await app.SignUp("other@teams.test");
        var panel = await LiveDriver.Find(owner, "/admin/posts", "panel::resource-page");
        (await panel.Set(new { ViewName = "My view", Search = "Welcome", Sort = "Title", Descending = true,
            FilterValues = new Dictionary<string, string> { ["WithCover"] = "1" }, ToggledColumns = new[] { "Body" } },
            ("ChangeView", ["save"]))).EnsureSuccessStatusCode();
        Assert.Contains("My view", panel.Html);
        (await panel.Call("ChangeView", "default")).EnsureSuccessStatusCode();
        var reloaded = await LiveDriver.Find(owner, "/admin/posts", "panel::resource-page");
        Assert.Equal("Welcome", (string?)reloaded.Data["Search"]);
        Assert.Equal("Title", (string?)reloaded.Data["Sort"]);
        Assert.Equal("1", (string?)reloaded.Data["FilterValues"]!["WithCover"]);
        Assert.Equal("Body", (string?)reloaded.Data["ToggledColumns"]![0]);
        var stale = await LiveDriver.Find(owner, "/admin/posts", "panel::resource-page");
        (await reloaded.Set(new { ViewName = "Copy" }, ("ChangeView", ["save"]))).EnsureSuccessStatusCode();
        Assert.Contains("Copy", reloaded.Html);
        (await stale.Call("ChangeView", "delete")).EnsureSuccessStatusCode();
        Assert.Contains("Views changed", stale.Html);
        (await reloaded.Call("ChangeView", "reset")).EnsureSuccessStatusCode();
        Assert.Equal("", (string?)reloaded.Data["Search"]);
        (await reloaded.Call("LoadView", "Copy")).EnsureSuccessStatusCode();
        Assert.Equal("Welcome", (string?)reloaded.Data["Search"]);
        Assert.DoesNotContain("My view", await other.GetStringAsync("/admin/posts"));
        var foreign = await LiveDriver.Find(other, "/admin/posts", "panel::resource-page");
        Assert.Equal(HttpStatusCode.Forbidden, (await foreign.Call("LoadView", "My view")).StatusCode);

        // Simulate a deployment that removed a previously toggleable column.
        await app.Run(async () =>
        {
            var keys = await DB.Table("app_settings").Where("scope_key", "application").Pluck("setting_key");
            var store = new Setting<SavedFilterSet>(Assert.Single(keys.Cast<string>(), k => k.StartsWith("panel.views.")), new(new()));
            var saved = await store.Read();
            saved.Value.Views["My view"].Columns.Add("RemovedColumn");
            await store.Set(saved.Value, saved.Revision);
        });
        var outdated = await LiveDriver.Find(owner, "/admin/posts", "panel::resource-page");
        Assert.Contains("outdated fields", await owner.GetStringAsync("/admin/posts"));
        Assert.Equal("", (string?)outdated.Data["Search"]);
        Assert.DoesNotContain("RemovedColumn", outdated.Data["ToggledColumns"]!.ToString());
        (await outdated.Call("ChangeView", "save")).EnsureSuccessStatusCode();
        Assert.DoesNotContain("outdated fields", await owner.GetStringAsync("/admin/posts"));
    }
}
