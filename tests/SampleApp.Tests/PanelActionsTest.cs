using System.Net;
using System.Text;
using DotBlaze;
using DotBlaze.Actions;
using DotBlaze.Forms.Components;
using DotBlaze.Panel;
using DotBlaze.Panel.Live;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Panel.Resources.Posts;
using SampleApp.Models;
using SampleApp.Panel.Resources.Showcase.Actions;
using Action = DotBlaze.Actions.Action;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class PanelActionsTest(BlogApp app) : IClassFixture<BlogApp>
{
    Task<User> UserFor(string email) => app.Run(() => User.Where(u => u.Email == email).FirstOrFail());
    Task<Post> CreatePost(long owner, string title) => app.Run(async () => { var post = new Post { UserId = owner, Title = title, Body = "Body" }; await post.Save(); return post; });
    Task<ShowcaseTask> CreateTask(long owner, string title, DateTime? deleted = null) =>
        app.Run(async () => { var task = new ShowcaseTask { UserId = owner, Title = title, DeletedAt = deleted }; await task.Save(); return task; });
    Task<ShowcaseTask?> FindTask(long id) => app.Run(() => ShowcaseTask.WithTrashed().Where(t => t.Id == id).First());

    [Fact]
    public void Fluent_api_keeps_types_and_validates_input()
    {
        var replicate = ReplicateAction.Make().Label("Copy").Icon("heroicon-m-square-2-stack").Color("gray").ExcludeAttributes("Title").SlideOver();
        Assert.Equal("Copy", replicate.LabelText);
        Assert.True(replicate.IsSlideOver);
        var create = CreateAction.Make().Label("New").Modal().CreateAnother(false);
        Assert.True(create.OpensInModal && !create.CanCreateAnother && create.HasModal);
        var group = ActionGroup.Make(ViewAction.Make(), ActionGroup.Make(DeleteAction.Make()));
        Assert.Equal(["view", "delete"], group.Actions.Select(a => a.Name));
        Assert.All(group.Actions, a => Assert.Same(group, a.Group));
        Assert.Equal("4xl", Action.Make("go").Schema(TextInput.Make("A")).ModalWidth);
        Assert.Equal("md", DeleteAction.Make().ModalWidth);
        Assert.True(DeleteAction.Make().IsConfirmationModal);
        Assert.Equal("Publish now", Action.Make("publish-now").LabelText);
        Assert.True(BulkActionGroup.Make(DeleteBulkAction.Make()).IsBulk);
        Assert.Throws<ArgumentException>(() => Action.Make("Bad Name"));
        Assert.Throws<ArgumentException>(() => Action.Make("x").ExtraAttributes(new Dictionary<string, string> { ["onclick"] = "alert(1)" }));
        Assert.Throws<ArgumentException>(() => Action.Make("x").ModalWidth("huge"));
        Assert.Throws<ArgumentException>(() => Action.Make("x").KeyBindings("mod+<"));
        Assert.Throws<ArgumentException>(() => ActionGroup.Make().DropdownPlacement("left"));
    }

    [Fact]
    public void Crud_targets_fall_back_without_mutating_actions_and_keep_explicit_urls_and_modals()
    {
        var options = app.Services.GetServices<PanelOptions>().Single(p => p.IdValue == "admin");
        var url = new UrlHelper(new ActionContext { HttpContext = new DefaultHttpContext(), RouteData = new Microsoft.AspNetCore.Routing.RouteData() });
        var page = new PanelView { Options = options, Navigation = [], Resource = new ShowcaseTaskResource(), LiveComponent = new ResourcePageComponent(null!) };
        var context = new ActionTriggerContext(page, url, "row", RecordId: "1");
        foreach (var action in new Action[] { CreateAction.Make(), ViewAction.Make(), EditAction.Make() })
        {
            var target = PanelActions.Target(context, action);
            Assert.Null(target.Href);
            Assert.Contains("MountAction", target.Click);
            Assert.False(action.OpensInModal);
        }
        Assert.Equal(("/custom", (string?)null), PanelActions.Target(context, ViewAction.Make().Url("/custom")));
        page.LiveComponent = null;
        Assert.Equal(((string?)null, (string?)null), PanelActions.Target(context, ViewAction.Make()));

        var fullPage = new PanelView { Options = options, Navigation = [], Resource = new PostResource(), LiveComponent = new ResourcePageComponent(null!) };
        var fullContext = new ActionTriggerContext(fullPage, url, "row", RecordId: "1");
        foreach (var action in new Action[] { CreateAction.Make(), ViewAction.Make(), EditAction.Make() })
        {
            var target = PanelActions.Target(fullContext, action);
            Assert.NotNull(target.Href);
            Assert.Null(target.Click);
        }
        var modal = PanelActions.Target(fullContext, ViewAction.Make().Modal());
        Assert.Null(modal.Href);
        Assert.Contains("MountAction", modal.Click);
    }

    [Fact]
    public async Task Row_groups_header_actions_and_custom_slide_over_actions_render_and_run()
    {
        var browser = await app.SignUp("actions-posts@example.test");
        var owner = await UserFor("actions-posts@example.test");
        var other = await app.SignUp("actions-posts-other@example.test");
        var post = await CreatePost(owner.Id, "Action owned");
        var foreign = await CreatePost((await UserFor("actions-posts-other@example.test")).Id, "Action foreign");
        var html = await browser.GetStringAsync("/admin/posts");
        Assert.Contains("data-fi-dropdown", html);
        Assert.Contains("role=\"menuitem\"", html);
        Assert.Contains("fi-ac-link", html);
        Assert.Contains("Change title", html);
        Assert.Contains("data-fi-bulk", html);

        var table = await LiveDriver.Find(browser, "/admin/posts", "panel::resource-page");
        Assert.Equal(HttpStatusCode.Forbidden, (await table.Call("MountAction", "no-such-action", post.Id.ToString())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await table.Call("MountAction", "retitle", foreign.Id.ToString())).StatusCode);
        // URL/page actions never mount.
        Assert.Equal(HttpStatusCode.Forbidden, (await table.Call("MountAction", "edit", post.Id.ToString())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await table.Call("MountAction", "retitle", post.Id.ToString())).StatusCode);
        Assert.Contains("fi-modal-slide-over", table.Html);
        Assert.Contains("value=\"Action owned\"", table.Html);
        await table.Set(new Dictionary<string, object?> { ["ActionData.Title"] = "" }, ("ConfirmAction", []));
        Assert.Contains("is required", table.Html);
        await table.Set(new Dictionary<string, object?> { ["ActionData.Title"] = "Action retitled" }, ("ConfirmAction", []));
        Assert.Contains("Title changed", table.Html);
        await app.AssertDatabaseHas("posts", new { id = post.Id, title = "Action retitled" });

        // Replicate asks for the copy's title, then opens the copy's edit page.
        await table.Call("MountAction", "replicate", post.Id.ToString());
        Assert.Contains("Action retitled (copy)", table.Html);
        Assert.Equal(HttpStatusCode.OK, (await table.Call("ConfirmAction")).StatusCode);
        var copy = await app.Run(() => Post.Where(p => p.Title == "Action retitled (copy)").FirstOrFail());
        Assert.Equal(owner.Id, copy.UserId);
        Assert.Equal($"/admin/posts/{copy.Id}/edit", table.Effects.GetProperty("redirect").GetString());

        // Header actions: view link and delete on the edit page, edit link and a group on the view page.
        var edit = await browser.GetStringAsync($"/admin/posts/{post.Id}/edit");
        Assert.Contains($"/admin/posts/{post.Id}\"", edit);
        Assert.Contains("Replicate", edit);
        var view = await browser.GetStringAsync($"/admin/posts/{post.Id}");
        Assert.Contains($"/admin/posts/{post.Id}/edit\"", view);
        Assert.Contains("data-fi-dropdown", view);
        var editor = await LiveDriver.Find(browser, $"/admin/posts/{post.Id}/edit", "panel::resource-page");
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.Call("MountAction", "delete", foreign.Id.ToString())).StatusCode);
        await editor.Call("MountAction", "replicate");
        Assert.Equal(HttpStatusCode.OK, (await editor.Call("ConfirmAction")).StatusCode);
        Assert.Contains("/edit", editor.Effects.GetProperty("redirect").GetString());

        // Bulk export of the selection only.
        await table.Set(new { SelectedRecords = new[] { post.Id.ToString() } }, ("MountAction", ["export-selected"]));
        Assert.Equal(HttpStatusCode.OK, (await table.Call("ConfirmAction")).StatusCode);
        var exported = Encoding.UTF8.GetString(Convert.FromBase64String(table.Effects.GetProperty("download").GetProperty("content").GetString()!));
        Assert.Contains("Action retitled", exported);
        Assert.DoesNotContain("(copy)", exported);
        await table.Set(new { SelectedRecords = new[] { foreign.Id.ToString() } }, ("MountAction", ["export-selected"]));
        Assert.Equal(HttpStatusCode.NotFound, (await table.Call("ConfirmAction")).StatusCode);
    }

    [Fact]
    public async Task Missing_pages_fall_back_to_modal_create_view_edit_and_follow_policies()
    {
        var browser = await app.SignUp("actions-tasks@example.test");
        var owner = await UserFor("actions-tasks@example.test");
        await app.SignUp("actions-tasks-other@example.test");
        var foreign = await CreateTask((await UserFor("actions-tasks-other@example.test")).Id, "Foreign task");
        var table = await LiveDriver.Find(browser, "/admin/showcase-tasks", "panel::resource-page");
        var page = await browser.GetStringAsync("/admin/showcase-tasks");
        Assert.Contains("New task", page);
        Assert.Contains("data-fi-keybindings=", page);

        Assert.Equal(HttpStatusCode.OK, (await table.Call("MountAction", "create")).StatusCode);
        Assert.Contains("Create task", table.Html);
        Assert.Contains("Create &amp; create another", table.Html);
        await table.Set(new Dictionary<string, object?> { ["ActionData.Title"] = "", ["ActionData.Status"] = "todo" }, ("ConfirmAction", []));
        Assert.Contains("Title is required", table.Html);
        await table.Set(new Dictionary<string, object?> { ["ActionData.Title"] = "Modal task", ["ActionData.Status"] = "doing" }, ("CreateAnother", []));
        Assert.Contains("Create task", table.Html);
        var task = await app.Run(() => ShowcaseTask.Where(t => t.Title == "Modal task").FirstOrFail());
        Assert.Equal(owner.Id, task.UserId);
        Assert.Equal("doing", task.Status);
        await table.Call("CancelAction");

        Assert.Contains("data-fi-action=\"view\"", table.Html);
        Assert.Contains("data-fi-action=\"edit\"", table.Html);
        Assert.Equal(HttpStatusCode.NotFound, (await table.Call("MountAction", "view", foreign.Id.ToString())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await table.Call("MountAction", "view", task.Id.ToString())).StatusCode);
        Assert.Contains("View task", table.Html);
        Assert.Contains("Modal task", table.Html);
        await table.Call("ConfirmAction");
        Assert.DoesNotContain("<dialog", table.Html);
        Assert.Equal(HttpStatusCode.NotFound, (await table.Call("MountAction", "edit", foreign.Id.ToString())).StatusCode);
        await table.Call("MountAction", "edit", task.Id.ToString());
        Assert.Contains("fi-modal-slide-over", table.Html);
        await table.Set(new Dictionary<string, object?> { ["ActionData.Title"] = "Modal task edited" }, ("ConfirmAction", []));
        Assert.Equal("Modal task edited", (await FindTask(task.Id))!.Title);

        await table.Call("MountAction", "set-status", task.Id.ToString());
        Assert.Contains("Change the status", table.Html);
        await table.Set(new Dictionary<string, object?> { ["ActionData.Status"] = "nope" }, ("ConfirmAction", []));
        Assert.Equal("doing", (await FindTask(task.Id))!.Status);
        await table.Set(new Dictionary<string, object?> { ["ActionData.Status"] = "done" }, ("ConfirmAction", []));
        Assert.Equal("done", (await FindTask(task.Id))!.Status);

        // Restore and force delete only apply to trashed records; delete only to records that are not.
        Assert.Equal(HttpStatusCode.Forbidden, (await table.Call("MountAction", "restore", task.Id.ToString())).StatusCode);
        await table.Call("MountAction", "delete", task.Id.ToString());
        await table.Call("ConfirmAction");
        Assert.NotNull((await FindTask(task.Id))!.DeletedAt);
        Assert.DoesNotContain("Modal task edited", table.Html);
        await table.Set(new Dictionary<string, object?> { ["FilterValues.trashed"] = "only" });
        Assert.Contains("Modal task edited", table.Html);
        Assert.Equal(HttpStatusCode.NotFound, (await table.Call("MountAction", "set-status", task.Id.ToString())).StatusCode);
        await table.Call("MountAction", "restore", task.Id.ToString());
        await table.Call("ConfirmAction");
        Assert.Null((await FindTask(task.Id))!.DeletedAt);
        Assert.Equal(HttpStatusCode.Forbidden, (await table.Call("MountAction", "force-delete", task.Id.ToString())).StatusCode);
        await table.Set(new Dictionary<string, object?> { ["FilterValues.trashed"] = "with" });
        await table.Call("MountAction", "delete", task.Id.ToString()); await table.Call("ConfirmAction");
        await table.Call("MountAction", "force-delete", task.Id.ToString()); await table.Call("ConfirmAction");
        Assert.Null(await FindTask(task.Id));
        Assert.Equal(HttpStatusCode.BadRequest, (await table.Set(new Dictionary<string, object?> { ["FilterValues.trashed"] = "all" })).StatusCode);
    }

    [Fact]
    public async Task Bulk_actions_validate_ids_against_the_scoped_query_and_skip_records_they_do_not_apply_to()
    {
        var browser = await app.SignUp("actions-bulk@example.test");
        var owner = await UserFor("actions-bulk@example.test");
        await app.SignUp("actions-bulk-other@example.test");
        var foreign = await CreateTask((await UserFor("actions-bulk-other@example.test")).Id, "Bulk foreign");
        var first = await CreateTask(owner.Id, "Bulk first");
        var second = await CreateTask(owner.Id, "Bulk second");
        var trashed = await CreateTask(owner.Id, "Bulk trashed", DateTime.UtcNow);
        var table = await LiveDriver.Find(browser, "/admin/showcase-tasks", "panel::resource-page");
        Assert.Contains("Bulk actions", await browser.GetStringAsync("/admin/showcase-tasks"));

        await table.Set(new { SelectedRecords = new[] { first.Id.ToString(), foreign.Id.ToString() } }, ("MountAction", ["mark-done"]));
        Assert.Equal(HttpStatusCode.NotFound, (await table.Call("ConfirmAction")).StatusCode);
        Assert.Equal("todo", (await FindTask(first.Id))!.Status);
        await table.Call("CancelAction");
        Assert.Equal(HttpStatusCode.Forbidden, (await table.Set(new { SelectedRecords = new[] { first.Id.ToString() } }, ("MountAction", ["mark-done", first.Id.ToString()]))).StatusCode);
        table = await LiveDriver.Find(browser, "/admin/showcase-tasks", "panel::resource-page");
        await table.Set(new { SelectedRecords = new[] { first.Id.ToString(), second.Id.ToString() } }, ("MountAction", ["mark-done"]));
        Assert.Equal(HttpStatusCode.OK, (await table.Call("ConfirmAction")).StatusCode);
        Assert.Contains("Marked as done", table.Html);
        Assert.Equal("done", (await FindTask(second.Id))!.Status);

        // Restore skips records that are not trashed; delete skips trashed ones.
        await table.Set(new { SelectedRecords = new[] { first.Id.ToString(), trashed.Id.ToString() } }, ("MountAction", ["restore-selected"]));
        await table.Call("ConfirmAction");
        Assert.Null((await FindTask(trashed.Id))!.DeletedAt);
        await table.Set(new { SelectedRecords = new[] { first.Id.ToString(), second.Id.ToString() } }, ("MountAction", ["delete-selected"]));
        await table.Call("ConfirmAction");
        Assert.NotNull((await FindTask(first.Id))!.DeletedAt);
        await table.Set(new { SelectedRecords = new[] { first.Id.ToString(), second.Id.ToString(), trashed.Id.ToString() } }, ("MountAction", ["force-delete-selected"]));
        await table.Call("ConfirmAction");
        Assert.Null(await FindTask(first.Id));
        Assert.NotNull(await FindTask(trashed.Id));
        Assert.NotNull(await FindTask(foreign.Id));
    }
}
