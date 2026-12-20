using System.Net;
using DotBlaze;
using DotBlaze.ActivityLog;
using DotBlaze.Permission;
using SampleApp.Editorial;
using SampleApp.Models;
using static SampleApp.Editorial.EditorialTeam;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class EditorialTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Roles_are_scoped_versioned_and_atomic()
    {
        await app.Run(async () =>
        {
            var one = Permissions.Identity("user", 1);
            var other = Permissions.Identity("user", "1");
            var active = true;
            Permissions Store(string scope) => new(scope, ["edit"], key => Task.FromResult(active && key == one));
            var a = Store("one");
            var b = Store("two");
            await a.SetRole("editor", ["edit"], 0);
            await b.SetRole("editor", ["edit"], 0);
            await a.AssignRole(one, "editor", 1);
            await a.AssignRole(one, "editor", 2);
            Assert.Single(Assert.Single((await a.Read()).Roles).Members);
            Assert.True(await a.HasPermission(one, "edit"));
            Assert.False(await a.HasPermission(other, "edit"));
            Assert.False(await b.HasPermission(one, "edit"));
            Assert.False(await a.HasPermission(one, "unknown"));
            await Assert.ThrowsAsync<StaleRolesException>(() => a.RevokeRole(one, "editor", 2));
            await Assert.ThrowsAsync<ArgumentException>(() => a.SyncRoles(one, ["unknown"], 3));
            Assert.True(await a.HasPermission(one, "edit"));
            active = false;
            Assert.False(await a.HasPermission(one, "edit"));
            active = true;
            await Assert.ThrowsAsync<ArgumentException>(() => a.DeleteRole("editor", 3));
            await a.RevokeRole(one, "editor", 3);
            Assert.False(await a.HasPermission(one, "edit"));
            await a.DeleteRole("editor", 4);
            Assert.Empty((await a.Read()).Roles);
        });
    }

    [Fact]
    public async Task Only_one_writer_can_apply_a_given_revision()
    {
        Permissions Store() => new("concurrent", ["edit"], _ => Task.FromResult(true));
        await app.Run(() => Store().SetRole("editor", ["edit"], 0));
        async Task<bool> Assign(string subject)
        {
            try { await app.Run(() => Store().AssignRole(subject, "editor", 1)); return true; }
            catch (StaleRolesException) { return false; }
        }
        var results = await Task.WhenAll(Task.Run(() => Assign("first")), Task.Run(() => Assign("second")));
        Assert.Single(results, ok => ok);
        var directory = await app.Run(() => Store().Read());
        Assert.Equal(2, directory.Revision);
        Assert.Single(Assert.Single(directory.Roles).Members);
    }

    [Fact]
    public async Task Audit_requires_transaction_redacts_and_rolls_back()
    {
        await app.Run(async () =>
        {
            var log = new Activity("test", "system");
            Task Record() => log.Record("item", "1", "changed", new Dictionary<string, Change>
            {
                ["Title"] = new("before", "after"), ["Password"] = new(null, "secret"),
                ["remember_token"] = new(null, "secret"), ["TwoFactorRecoveryCodes"] = new(null, "secret")
            });
            await Assert.ThrowsAsync<InvalidOperationException>(Record);
            await Assert.ThrowsAsync<ArgumentException>(() => DB.Transaction(async () =>
            {
                await Record();
                throw new ArgumentException();
            }));
            Assert.Empty(await Activity.History("test", "item", "1"));
            await DB.Transaction(Record);
            var entry = Assert.Single(await Activity.History("test", "item", "1"));
            Assert.DoesNotContain("secret", entry.ChangesJson);
            Assert.Equal("after", Assert.Single(entry.Changes).Value.After);
            Assert.Empty(await Activity.History("other", "item", "1"));
            var output = new StringWriter();
            Assert.Equal(0, await Artisan.Call("activity:prune test 2099-01-01", output));
            Assert.Contains("Matching entries: 1", output.ToString());
            Assert.Single(await Activity.History("test", "item", "1"));
            await DB.Transaction(Record);
            Assert.Equal(0, await Artisan.Call("activity:prune test 2099-01-01 --batch=1 --apply", output));
            Assert.Single(await Activity.History("test", "item", "1"));
        });
    }

    [Fact]
    public async Task Support_rechecks_privileges_and_audits_expiry_and_revocation()
    {
        using var clock = Date.Freeze(Date.UtcNow);
        var (admin, cookies) = app.BrowserWithCookies();
        await app.SignUp("support@editorial.test", admin);
        var editor = await app.SignUp("target@editorial.test");
        await app.SignUp("observer@editorial.test");
        Task<long> Id(string name) => app.Run(async () => (await User.Where(u => u.Email == name + "@editorial.test").FirstOrFail()).Id);
        var (a, e, r) = (await Id("support"), await Id("target"), await Id("observer"));
        var team = (await app.Run(() => Seed("Support", a, e, r))).TeamId;
        var path = $"/_support/{team}";
        string Cookie() => cookies.GetCookies(admin.BaseAddress!)[".dotblaze.session"]!.Value;
        Task<HttpResponseMessage> Start() => admin.Submit(path, path + "/start",
            new() { ["reason"] = "Check titles", ["password"] = "password123" });
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.GetAsync(path)).StatusCode);
        var before = Cookie();
        Assert.Equal(path, (await Start()).Location());
        Assert.NotEqual(before, Cookie());
        Assert.Contains("Read-only support", await admin.GetStringAsync(path));
        Assert.Equal(HttpStatusCode.Forbidden, (await Start()).StatusCode);
        clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(path)).StatusCode);
        Assert.Contains("Start support", await admin.GetStringAsync(path));
        Assert.Equal(path, (await Start()).Location());
        var roles = await app.Run(async () => (await EditorialTeam.FindOrFail(team)).Store());
        await app.Run(() => roles.RevokeRole(Subject(a), "admin", 5));
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(path)).StatusCode);
        await app.Run(() => roles.AssignRole(Subject(a), "admin", 6));
        await app.Run(() => roles.AssignRole(Subject(e), "admin", 7));
        Assert.Equal(HttpStatusCode.Forbidden, (await Start()).StatusCode);
        var events = await app.Run(() => Activity.History(Scope(team), "support", e.ToString()));
        Assert.Equal(["support.stop", "support.start", "support.stop", "support.start"], events.Select(x => x.ActionName));
        Assert.All(events, x => Assert.Equal(Subject(a), x.ActorKey));
    }

    [Fact]
    public async Task Manager_search_history_and_stale_editor_respect_team_boundaries()
    {
        var admin = await app.SignUp("manager@editorial.test");
        var editor = await app.SignUp("editor@editorial.test");
        var reviewer = await app.SignUp("reviewer@editorial.test");
        var outsider = await app.SignUp("outsider@editorial.test");
        Task<long> UserId(string name) => app.Run(async () => (await User.Where(u => u.Email == name + "@editorial.test").FirstOrFail()).Id);
        var a = await UserId("manager");
        var e = await UserId("editor");
        var r = await UserId("reviewer");
        var first = await app.Run(() => Seed("First", a, e, r));
        var second = await app.Run(() => Seed("Second", a, e, r));
        var root = $"/editorial/{first.TeamId}";
        var view = $"{root}/posts/{first.Id}";
        var edit = view + "/edit";
        var roles = root + "/roles";
        var search = root + "/_search?term=Shared";
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync(search)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reviewer.GetAsync(roles)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.GetAsync(edit)).StatusCode);
        var results = await reviewer.GetStringAsync(search);
        Assert.Contains(view, results);
        Assert.DoesNotContain($"/posts/{second.Id}", results);
        var manager = await LiveDriver.Find(admin, roles, "panel::role-manager");
        async Task Toggle(string subject, string role)
        {
            (await manager.Call("Edit", "member", subject)).EnsureSuccessStatusCode();
            (await manager.Call("Toggle", role)).EnsureSuccessStatusCode();
            (await manager.Call("Review")).EnsureSuccessStatusCode();
            Assert.Contains("Confirm changes", manager.Html);
            (await manager.Call("Confirm")).EnsureSuccessStatusCode();
        }
        await Toggle(Subject(a), "admin");
        Assert.Contains("last role administrator", manager.Html);
        (await manager.Set(new { NewRole = "temporary" }, ("Create", []))).EnsureSuccessStatusCode();
        (await manager.Call("Toggle", "posts.view")).EnsureSuccessStatusCode();
        (await manager.Call("Review")).EnsureSuccessStatusCode();
        (await manager.Call("Confirm")).EnsureSuccessStatusCode();
        Assert.Contains("temporary", manager.Html);
        (await manager.Call("Edit", "role", "temporary")).EnsureSuccessStatusCode();
        (await manager.Call("ReviewDeletion")).EnsureSuccessStatusCode();
        (await manager.Call("Confirm")).EnsureSuccessStatusCode();
        Assert.DoesNotContain("temporary", manager.Html);
        var staleManager = await LiveDriver.Find(admin, roles, "panel::role-manager");
        (await staleManager.Call("Edit", "member", Subject(r))).EnsureSuccessStatusCode();
        (await staleManager.Call("Toggle", "editor")).EnsureSuccessStatusCode();
        (await staleManager.Call("Review")).EnsureSuccessStatusCode();
        await Toggle(Subject(e), "editor");
        Assert.Contains("Changes saved", manager.Html);
        (await staleManager.Call("Confirm")).EnsureSuccessStatusCode();
        Assert.Contains("Roles changed", staleManager.Html);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.Set(new { Revision = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.Call("Confirm")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.GetAsync($"/editorial/{second.TeamId}/posts/{second.Id}/edit")).StatusCode);
        var live = await LiveDriver.Find(editor, edit, "panel::resource-page");
        (await live.Set(new Dictionary<string, object?> { ["Data.Title"] = "New headline" }, ("Save", []))).EnsureSuccessStatusCode();
        await app.AssertDatabaseHas("editorial_posts", new { id = first.Id, title = "New headline" });
        var timeline = await reviewer.GetStringAsync(view + "?event=updated");
        Assert.Contains("Activity history", timeline);
        Assert.Contains("Shared headline", timeline);
        Assert.DoesNotContain("Activity history", await editor.GetStringAsync(view));
        var stale = await LiveDriver.Find(editor, edit, "panel::resource-page");
        await Toggle(Subject(e), "editor");
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.GetAsync(edit)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await stale.Set(new Dictionary<string, object?> { ["Data.Title"] = "Blocked" }, ("Save", []))).StatusCode);
        await app.AssertDatabaseMissing("editorial_posts", new { title = "Blocked" });
        await app.Run(async () =>
        {
            var changes = await Activity.History(Scope(first.TeamId), "post", first.Id.ToString(), actionFilter: "updated");
            Assert.Equal(new Change("Shared headline", "New headline"), Assert.Single(changes).Changes["Title"]);
            Assert.Equal(2, (await Activity.History(Scope(first.TeamId), "member", Subject(e))).Count);
            var post = await EditorialPost.FindOrFail(first.Id);
            post.Title = "Outside transaction";
            await Assert.ThrowsAsync<InvalidOperationException>(() => post.Save());
            await Assert.ThrowsAsync<ArgumentException>(() => DB.Transaction(async () =>
            {
                post.Title = "Audit fails";
                await post.Save();
                await new Activity("invalid scope", "system").Record("post", "1", "invalid", new Dictionary<string, Change>());
            }));
        });
        await app.AssertDatabaseHas("editorial_posts", new { id = first.Id, title = "New headline" });
        await app.Run(async () =>
        {
            var post = await EditorialPost.FindOrFail(first.Id);
            await DB.Transaction(async () =>
            {
                post.Title = "Second";
                await post.Save();
                await post.Save();
                post.Title = "Third";
                await post.Save();
                await post.Delete();
                await post.Restore();
                await post.ForceDelete();
            });
            var rows = await Activity.History(Scope(first.TeamId), "post", first.Id.ToString());
            Assert.Equal(["deleted", "restored", "trashed", "updated", "updated", "updated", "created"], rows.Select(i => i.ActionName));
            Assert.Equal(new Change("Second", "Third"), rows[3].Changes["Title"]);
            Assert.Equal(new Change("New headline", "Second"), rows[4].Changes["Title"]);
        });
    }
}
