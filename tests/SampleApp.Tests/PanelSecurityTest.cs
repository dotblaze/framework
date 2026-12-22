using System.Net;
using DotBlaze;
using DotBlaze.Actions;
using DotBlaze.Forms.Components;
using DotBlaze.Panel;
using DotBlaze.Panel.Resources;
using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Panel.Resources.RelationManagers;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using SampleApp.Models;
using PanelAction = DotBlaze.Actions.Action;
using Schema = DotBlaze.Schemas.Schema;

namespace SampleApp.Tests;

public sealed class SecurityRules
{
    public PanelAction[] Actions = [];
    public bool ParentAllowed = true;
    public string Link = "";
}
public sealed class PanelSecurityApp : BlogApp
{
    public SecurityRules Rules { get; } = new();
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services, Rules);
            services.AddPanel(DotBlaze.Panel.Panel.Make().Id("secure").Path("secure").Access(_ => Task.FromResult(Auth.Check()))
                .Resources(typeof(SecurePosts), typeof(SecureUsers), typeof(SecureNestedPosts)));
        });
    }
}
public sealed class SecurePosts(SecurityRules rules) : DotBlaze.Panel.Resources.Resource<Post>
{
    public override string Slug => "posts";
    public override Task<bool> CanView() => Task.FromResult(true);
    protected override Task<bool> CanDelete(Post record) => Task.FromResult(true);
    protected override Task<bool> CanEdit(Post record) => Task.FromResult(true);
    public override Schema Form(Schema schema) => schema.Components(TextInput.Make("Title").Required());
    public override Table<Post> Table(Table<Post> table) => table.Columns(new LinkColumn("Title").Url(_ => rules.Link)).RecordActions(rules.Actions);
    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration> { ["index"] = Page.Route<ListRecords<SecurePosts>>("/") };
}
/// <summary>A column that uses the default cell view.</summary>
public sealed class LinkColumn(string name) : Column(name);
public sealed class SecureUsers(SecurityRules rules) : DotBlaze.Panel.Resources.Resource<User>
{
    public override string Slug => "users";
    public override Query<User> GetQuery() => User.Where(u => u.Id == (long)Auth.Id()!);
    public override Task<bool> CanView() => Task.FromResult(true);
    protected override Task<bool> CanViewRecord(User record) => Task.FromResult(rules.ParentAllowed);
    protected override Task<bool> CanEdit(User record) => Task.FromResult(true);
    public override Schema Form(Schema schema) => schema.Components(TextInput.Make("Name"), Repeater.Make("Posts").Relationship()
        .Schema(TextInput.Make("Title").Required().Unique<Post>(ignoreRecord: true), TextInput.Make("Body").Required()));
    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration>
    {
        ["index"] = Page.Route<ListRecords<SecureUsers>>("/"),
        ["edit"] = Page.Route<EditRecord<SecureUsers>>("/{record}/edit"),
        ["posts"] = Page.Route<ManageRelatedRecords<SecureUsers, SecurePostsManager>>("/{record}/manage"),
        ["nested"] = Page.Route<ManageRelatedRecords<SecureUsers, SecureNestedManager>>("/{record}/nested"),
    };
}
public sealed class SecurePostsManager(SecurityRules rules) : RelationManager<User, Post>
{
    public override string Relationship => "Posts";
    public override Task<bool> CanView() => Task.FromResult(true);
    protected override Task<bool> CanDelete(Post record) => Task.FromResult(true);
    protected override Task<bool> CanEdit(Post record) => Task.FromResult(true);
    public override Schema Form(Schema schema) => schema.Components(TextInput.Make("Title").Required());
    public override Table<Post> Table(Table<Post> table) => table.Columns(TextColumn.Make("Title")).RecordActions(rules.Actions);
}
public sealed class SecureNestedManager : RelationManager<User, Post>
{
    public override string Relationship => "Posts";
    public override Type? RelatedResource => typeof(SecureNestedPosts);
}
public sealed class SecureNestedPosts : DotBlaze.Panel.Resources.Resource<Post>
{
    public override string Slug => "nested-posts";
    public override Type? ParentResource => typeof(SecureUsers);
    public override Task<bool> CanView() => Task.FromResult(true);
    public override Table<Post> Table(Table<Post> table) => table.Columns(TextColumn.Make("Title"));
    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration> { ["index"] = Page.Route<ListRecords<SecureNestedPosts>>("/") };
}

[Collection("app")]
public sealed class PanelSecurityTest(PanelSecurityApp app) : IClassFixture<PanelSecurityApp>
{
    async Task<(HttpClient Browser, User User, Post Post)> Start(string name)
    {
        var browser = await app.SignUp(name + "@example.test");
        return await app.Run(async () =>
        {
            var user = await User.Where(u => u.Email == name + "@example.test").FirstOrFail();
            var post = new Post { Title = name, Body = "Body", UserId = user.Id };
            await post.Save();
            return (browser, user, post);
        });
    }

    public static TheoryData<string> Refused => new() { "missing", "hidden", "unauthorized", "hidden-group" };
    static PanelAction[] Actions(string rule) => rule switch
    {
        "missing" => [],
        "hidden" => [EditAction.Make().Visible(_ => false), DeleteAction.Make().Visible(_ => false)],
        "unauthorized" => [EditAction.Make().Authorize(_ => Task.FromResult(false)), DeleteAction.Make().Authorize(_ => Task.FromResult(false))],
        "hidden-group" => [ActionGroup.Make(EditAction.Make(), DeleteAction.Make()).Visible(_ => false)],
        _ => [EditAction.Make(), ActionGroup.Make(DeleteAction.Make())],
    };

    [Theory, MemberData(nameof(Refused))]
    public async Task The_delete_page_refuses_what_the_actions_do_not_offer(string rule)
    {
        app.Rules.Actions = Actions(rule);
        var (browser, _, post) = await Start("sec-page-" + rule);
        var url = $"/secure/posts/{post.Id}/delete";
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.Submit("/posts/create", url, [])).StatusCode);
        await app.AssertDatabaseHas("posts", new { id = post.Id });

        app.Rules.Actions = Actions("offered");
        Assert.Contains("Delete this record?", await browser.GetStringAsync(url));
        Assert.Equal(HttpStatusCode.Redirect, (await browser.Submit(url, url, [])).StatusCode);
        await app.AssertDatabaseMissing("posts", new { id = post.Id });
    }

    [Theory, MemberData(nameof(Refused))]
    public async Task Relation_managers_refuse_what_the_actions_do_not_offer(string rule)
    {
        app.Rules.Actions = Actions(rule);
        var (browser, user, post) = await Start("sec-rel-" + rule);
        var page = $"/secure/users/{user.Id}/manage";
        foreach (var method in new[] { "EditRecord", "DeleteRecord" })
            Assert.Equal(HttpStatusCode.Forbidden, (await (await LiveDriver.Find(browser, page, "panel::relation-manager")).Call(method, post.Id.ToString())).StatusCode);

        app.Rules.Actions = Actions("offered");
        var editing = await LiveDriver.Find(browser, page, "panel::relation-manager");
        var deleting = await LiveDriver.Find(browser, page, "panel::relation-manager");
        Assert.Equal(HttpStatusCode.OK, (await editing.Call("EditRecord", post.Id.ToString())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await deleting.Call("DeleteRecord", post.Id.ToString())).StatusCode);
        // Checked again when the dialog is confirmed.
        app.Rules.Actions = Actions(rule);
        Assert.Equal(HttpStatusCode.Forbidden, (await editing.Call("ConfirmAction")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await deleting.Call("ConfirmAction")).StatusCode);
        await app.AssertDatabaseHas("posts", new { id = post.Id });
        app.Rules.Actions = Actions("offered");
        Assert.Equal(HttpStatusCode.OK, (await deleting.Call("ConfirmAction")).StatusCode);
        await app.AssertDatabaseMissing("posts", new { id = post.Id });
    }

    [Fact]
    public async Task Script_urls_are_not_rendered_in_columns_and_actions()
    {
        app.Rules.Actions = [PanelAction.Make("site").Url(_ => app.Rules.Link)];
        var (browser, _, _) = await Start("sec-links");
        app.Rules.Link = "javascript:alert(1)";
        Assert.DoesNotContain("javascript:alert", await browser.GetStringAsync("/secure/posts"));
        app.Rules.Link = "https://example.test/ok";
        Assert.True(System.Text.RegularExpressions.Regex.Matches(await browser.GetStringAsync("/secure/posts"), "href=\"https://example.test/ok\"").Count >= 2);
    }

    [Fact]
    public async Task Nested_resources_require_view_permission_on_the_parent_record()
    {
        var (browser, user, post) = await Start("sec-parent");
        app.Rules.ParentAllowed = true;
        Assert.Contains(post.Title, await browser.GetStringAsync($"/secure/users/{user.Id}/nested"));
        var manager = await LiveDriver.Find(browser, $"/secure/users/{user.Id}/nested", "panel::relation-manager");
        app.Rules.ParentAllowed = false;
        try
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await manager.Call("ApplySearch")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync($"/secure/users/{user.Id}/nested")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync($"/secure/users/{user.Id}/nested-posts")).StatusCode);
        }
        finally { app.Rules.ParentAllowed = true; }
    }

    [Fact]
    public async Task Database_rules_run_in_relationship_repeaters_and_skip_the_item_itself()
    {
        var (_, _, taken) = await Start("sec-taken");
        var (browser, user, own) = await Start("sec-own");
        var page = $"/secure/users/{user.Id}/edit";
        var live = await LiveDriver.Find(browser, page, "panel::resource-page");
        await live.Set(new Dictionary<string, object?> { ["RepeaterData.Posts.0.Body"] = "Changed" }, ("Save", []));
        Assert.True(live.Effects.TryGetProperty("redirect", out _), live.Html);   // its own title is not taken
        await app.AssertDatabaseHas("posts", new { id = own.Id, body = "Changed" });

        live = await LiveDriver.Find(browser, page, "panel::resource-page");
        await live.Set(new Dictionary<string, object?> { ["RepeaterData.Posts.0.Title"] = taken.Title }, ("Save", []));
        Assert.Contains("has already been taken", live.Html);
        await app.AssertDatabaseHas("posts", new { id = own.Id, title = own.Title });
    }

    [Fact]
    public async Task Database_rules_run_in_nested_repeaters_and_builders()
    {
        var (_, _, post) = await Start("sec-nested-rule");
        Field[] fields =
        [
            Repeater.Make("Items").Schema(Repeater.Make("Children").Schema(TextInput.Make("Title").Exists<Post>())),
            Builder.Make("Items").Blocks(Block.Make("item").Schema(Repeater.Make("Children").Schema(TextInput.Make("Title").Exists<Post>()))),
        ];
        await app.Run(async () =>
        {
            foreach (var field in fields)
            {
                string Value(string title)
                {
                    var item = "{\"Children\":[{\"Title\":\"" + title + "\"}]}";
                    return field is Builder ? "[{\"type\":\"item\",\"data\":" + item + "}]" : "[" + item + "]";
                }
                Assert.Null(await field.ValidateAsync(Value(post.Title), new Dictionary<string, string>()));
                Assert.Contains("is invalid", await field.ValidateAsync(Value("nobody has this"), new Dictionary<string, string>()));
            }
        });
    }

    [Fact]
    public async Task Uploads_on_the_public_disk_never_run_as_pages()
    {
        var paths = await app.Run(async () =>
        {
            async Task<string> Upload(string name, string content)
            {
                var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(content));
                return await new FormFile(stream, 0, stream.Length, "file", name).Store("security", disk: "public");
            }
            await Storage.Disk("public").Put("security/direct.html", "<script>alert(1)</script>");
            return new[] { await Upload("x.HTML", "<script>alert(1)</script>"), await Upload("x.svg", "<svg xmlns='http://www.w3.org/2000/svg'/>"), await Upload("x.pdf", "%PDF") };
        });
        Assert.EndsWith(".txt", paths[0]);
        async Task<(string? Type, string Policy, string Sniff)> Headers(string path)
        {
            var response = await app.Browser().GetAsync("/storage/" + path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (response.Content.Headers.ContentType?.MediaType, response.Headers.TryGetValues("Content-Security-Policy", out var v) ? string.Join(",", v) : "", string.Join(",", response.Headers.GetValues("X-Content-Type-Options")));
        }
        Assert.Equal(("text/plain", "", "nosniff"), await Headers(paths[0]));
        Assert.Equal(("application/pdf", "", "nosniff"), await Headers(paths[2]));
        foreach (var (path, type) in new[] { (paths[1], "image/svg+xml"), ("security/direct.html", "text/html") })
        {
            var headers = await Headers(path);
            Assert.Equal((type, "nosniff"), (headers.Type, headers.Sniff));
            Assert.Contains("sandbox", headers.Policy);
        }
        await app.Run(async () => { foreach (var path in paths.Append("security/direct.html")) await Storage.Disk("public").Delete(path); });
    }
}
