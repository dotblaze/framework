using System.Net;
using DotBlaze;
using DotBlaze.Actions;
using DotBlaze.Forms.Components;
using DotBlaze.Panel;
using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Schemas.Components;
using DotBlaze.Support;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using DotBlaze.Tables.Filters;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Models;
using Schema = DotBlaze.Schemas.Schema;

namespace SampleApp.Tests;

public sealed class BuilderPanelApp : BlogApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.AddPanel(DotBlaze.Panel.Panel.Make().Id("editor").Path("editor").BrandName("Editor")
                .Access(_ => Task.FromResult(Auth.User<User>()?.EmailVerifiedAt is not null)).Resources(typeof(BuilderPostResource)));
            services.AddPanel(DotBlaze.Panel.Panel.Make().Id("private").Path("private"));
        });
    }
}

public sealed class BuilderPostResource : DotBlaze.Panel.Resources.Resource<Post>
{
    public override Schema Form(Schema schema) => schema.Components(Section.Make("Post").Schema(
        TextInput.Make("Title").Required().MaxLength(255).Live().AfterStateUpdated((data, value) => data["CoverPath"] = value.ToLowerInvariant()),
        Select.Make("Body").Required().Options(new Dictionary<string, string> { ["draft"] = "Draft", ["published"] = "Published" }),
        TextInput.Make("UserId").Numeric().Disabled(),
        TextInput.Make("CoverPath").Visible(state => state.GetValueOrDefault("Body") == "draft")
    ));
    public override Table<Post> Table(Table<Post> table) => table
        .Columns(TextColumn.Make("Title").Searchable().Sortable(), TextColumn.Make("Body").Badge())
        // Filters on a bounded column: Oracle cannot compare the NCLOB body column with "=".
        .Filters(SelectFilter.Make("Title").Options(new Dictionary<string, string> { ["Generated title"] = "Generated", ["Other title"] = "Other" }))
        .RecordActions(EditAction.Make(), DeleteAction.Make(), DotBlaze.Actions.Action.Make("rename").Label("Rename").RequiresConfirmation()
            .Schema(TextInput.Make("Title").Required().MaxLength(255))
            .Authorize(record => Gate.Allows("update", record))
            .Handle(async (record, data) => {
                var post = (Post)record!; post.Title = data["Title"]; await post.Save();
                DotBlaze.Notifications.Notification.Make().Title("Rename saved").Success().Send();
            }))
        .ToolbarActions(DeleteBulkAction.Make());
    public override Query<Post> GetQuery() => Post.Where(p => p.UserId == (long)Auth.Id()!);
    protected override Post NewModel() => new() { UserId = (long)Auth.Id()! };
    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration>
    {
        ["index"] = Page.Route<BuilderList>("/"), ["create"] = Page.Route<BuilderCreate>("/new"), ["edit"] = Page.Route<BuilderEdit>("/{record}/change")
    };
}
public sealed class BuilderList : ListRecords<BuilderPostResource>;
public sealed class BuilderEdit : EditRecord<BuilderPostResource>;
public sealed class BuilderCreate : CreateRecord<BuilderPostResource>
{
    public override Task BeforeSave(IDictionary<string, string> data) { data["Title"] = data["Title"].Trim(); return Task.CompletedTask; }
}

[Collection("app")]
public sealed class PanelLiveTest(BuilderPanelApp app) : IClassFixture<BuilderPanelApp>
{
    [Fact]
    public async Task Live_form_validates_saves_and_locks_resource_identity()
    {
        var browser = await app.SignUp("panel-live@example.test");
        var live = await LiveDriver.Find(browser, "/admin/posts/create", "panel::resource-page");
        Assert.Equal(HttpStatusCode.BadRequest, (await live.Set(new { Data = (object?)null }, ("Save", []))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await live.Set(new { PanelId = "private" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await live.Set(new { PageKey = "posts.edit" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await live.Set(new Dictionary<string, object?> { ["Data.Title"] = "", ["Data.Body"] = "Kept body" }, ("Save", []))).StatusCode);
        Assert.Contains("Title is required", live.Html);
        Assert.Contains("Kept body", live.Html);
        await app.AssertDatabaseMissing("posts", new { body = "Kept body" });
        var saved = await live.Set(new Dictionary<string, object?> { ["Data.Title"] = "Live saved", ["Data.Body"] = "Live body", ["Data.UserId"] = "99999" }, ("Save", []));
        Assert.Equal(HttpStatusCode.Forbidden, saved.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await live.Set(new Dictionary<string, object?> { ["Data.Title"] = "Live saved", ["Data.Body"] = "Live body" }, ("Save", []))).StatusCode);
        Assert.Equal("/admin/posts", live.Effects.GetProperty("redirect").GetString());
        var owner = await app.Run(() => User.Where(u => u.Email == "panel-live@example.test").FirstOrFail());
        await app.AssertDatabaseHas("posts", new { title = "Live saved", user_id = owner.Id });
    }

    [Fact]
    public async Task Panels_custom_routes_hooks_filters_and_disabled_state_work_together()
    {
        var browser = await app.SignUp("panel-builder@example.test");
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("/private")).StatusCode);
        var form = await LiveDriver.Find(browser, "/editor/posts/new", "panel::resource-page");
        Assert.Equal(HttpStatusCode.OK, (await form.Set(new Dictionary<string, object?> { ["Data.Title"] = "  Generated title  ", ["Data.Body"] = "draft" })).StatusCode);
        Assert.Equal("  generated title  ", (string?)form.Data["Data"]!["CoverPath"]);
        Assert.Contains("panel-section", form.Html);
        Assert.Equal(HttpStatusCode.Forbidden, (await form.Set(new Dictionary<string, object?> { ["Data.UserId"] = "99999" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await form.Call("Save")).StatusCode);
        Assert.Equal("/editor/posts", form.Effects.GetProperty("redirect").GetString());
        var post = await app.Run(() => Post.Where(p => p.Title == "Generated title").FirstOrFail());
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync($"/editor/posts/{post.Id}/change")).StatusCode);
        var table = await LiveDriver.Find(browser, "/editor/posts", "panel::resource-page");
        await table.Set(new Dictionary<string, object?> { ["FilterValues.Title"] = "Other title" });
        Assert.Contains("No records found", table.Html);
        await table.Set(new Dictionary<string, object?> { ["FilterValues.Title"] = "Generated title" });
        Assert.Contains("Generated title", table.Html);
        Assert.Equal(HttpStatusCode.BadRequest, (await table.Set(new Dictionary<string, object?> { ["FilterValues.UserId"] = "1" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await table.Call("SortBy", "UserId")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await table.Set(new { SelectedRecords = (string[]?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await table.Set(new Dictionary<string, object?> { ["FilterValues.Title"] = null })).StatusCode);

        await ServiceScope.Run(app.Services, () => DB.Table("users").Where("email", "panel-builder@example.test").Update(new { email_verified_at = (DateTime?)null }));
        Assert.Equal(HttpStatusCode.Forbidden, (await table.Call("ApplySearch")).StatusCode);
    }

    [Fact]
    public async Task Mounted_actions_validate_reauthorize_and_bulk_delete_is_atomic()
    {
        var owner = await app.SignUp("panel-actions@example.test");
        var stranger = await app.SignUp("panel-other@example.test");
        async Task<Post> Create(HttpClient browser, string title)
        {
            var response = await browser.Submit("/editor/posts/new", "/editor/posts/new", new() { ["Title"] = title, ["Body"] = "draft", ["UserId"] = "99999" });
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            return await app.Run(() => Post.Where(p => p.Title == title).FirstOrFail());
        }
        var first = await Create(owner, "Action first");
        var second = await Create(owner, "Action second");
        var foreign = await Create(stranger, "Action foreign");
        var table = await LiveDriver.Find(owner, "/editor/posts", "panel::resource-page");
        Assert.Equal(HttpStatusCode.OK, (await table.Call("MountAction", "rename", first.Id.ToString())).StatusCode);
        Assert.Contains("<dialog", table.Html);
        Assert.Equal(HttpStatusCode.OK, (await table.Call("ConfirmAction")).StatusCode);
        Assert.Contains("Title is required", table.Html);
        await table.Set(new Dictionary<string, object?> { ["ActionData.Title"] = "Renamed" }, ("ConfirmAction", []));
        await app.AssertDatabaseHas("posts", new { id = first.Id, title = "Renamed" });
        Assert.Contains("Rename saved", await owner.GetStringAsync("/editor/posts"));
        Assert.Equal(HttpStatusCode.NotFound, (await table.Call("MountAction", "delete", foreign.Id.ToString())).StatusCode);
        await table.Set(new { SelectedRecords = new[] { first.Id.ToString(), foreign.Id.ToString() } }, ("MountAction", ["delete-selected"]));
        Assert.Equal(HttpStatusCode.NotFound, (await table.Call("ConfirmAction")).StatusCode);
        await app.AssertDatabaseHas("posts", new { id = first.Id });
        await table.Call("CancelAction");
        await table.Set(new { SelectedRecords = new[] { first.Id.ToString(), second.Id.ToString() } }, ("MountAction", ["delete-selected"]));
        Assert.Equal(HttpStatusCode.Forbidden, (await table.Set(new { ActionSelection = new[] { foreign.Id.ToString() } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await table.Call("ConfirmAction")).StatusCode);
        await app.AssertDatabaseMissing("posts", new { id = first.Id });
        await app.AssertDatabaseMissing("posts", new { id = second.Id });
        await app.AssertDatabaseHas("posts", new { id = foreign.Id });
    }

    [Fact]
    public async Task View_record_and_delete_from_edit_page_use_policy_and_redirect()
    {
        var owner = await app.SignUp("panel-view@example.test");
        await owner.Submit("/admin/posts/create", "/admin/posts/create", new() { ["Title"] = "Readable title", ["Body"] = "Readable body" });
        var post = await app.Run(() => Post.Where(p => p.Title == "Readable title").FirstOrFail());
        Assert.Contains("Readable body", await owner.GetStringAsync($"/admin/posts/{post.Id}"));
        var stranger = await app.SignUp("panel-view-other@example.test");
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/admin/posts/{post.Id}")).StatusCode);
        var editor = await LiveDriver.Find(owner, $"/admin/posts/{post.Id}/edit", "panel::resource-page");
        await editor.Call("MountAction", "delete", post.Id.ToString());
        Assert.Equal(HttpStatusCode.OK, (await editor.Call("ConfirmAction")).StatusCode);
        Assert.Equal("/admin/posts", editor.Effects.GetProperty("redirect").GetString());
    }

    [Fact]
    public void Field_conversion_is_invariant_and_invalid_values_are_rejected()
    {
        Assert.Equal(12.5m, PropertyPath.Convert("12.5", typeof(decimal)));
        Assert.Equal(true, PropertyPath.Convert("true", typeof(bool)));
        Assert.Equal(false, PropertyPath.Convert("", typeof(bool)));
        Assert.Null(PropertyPath.Convert("", typeof(int?)));
        Assert.Equal(new DateOnly(2026, 12, 1), PropertyPath.Convert("2026-12-01", typeof(DateOnly)));
        var id = Guid.NewGuid(); Assert.Equal(id, PropertyPath.Convert(id.ToString(), typeof(Guid)));
        Assert.Equal(DayOfWeek.Monday, PropertyPath.Convert("Monday", typeof(DayOfWeek)));
        Assert.Throws<FormatException>(() => PropertyPath.Convert("999", typeof(DayOfWeek)));
        Assert.Throws<FormatException>(() => PropertyPath.Convert("oops", typeof(long)));
        Assert.Throws<FormatException>(() => PropertyPath.Convert("truthy", typeof(bool)));
        Assert.NotNull(Checkbox.Make("Accepted").Required().Validate("false", new Dictionary<string, string>()));
    }
}
