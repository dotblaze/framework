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
using Microsoft.AspNetCore.TestHost;
using SampleApp.Models;
using Schema = DotBlaze.Schemas.Schema;

namespace SampleApp.Tests;

public sealed class NestedAccess
{
    public bool ParentAllowed = true;
    public bool ChildAllowed = true;
    public string? ReturnPage;
    public string? ParentRecordPage;
}
public sealed class NestedAuthorizationApp : BlogApp
{
    public NestedAccess Access { get; } = new();
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services, Access);
            services.AddPanel(DotBlaze.Panel.Panel.Make().Id("nest").Path("nest").Access(_ => Task.FromResult(Auth.Check()))
                .Resources(typeof(NestedUser), typeof(NestedPost), typeof(NestedTag)));
        });
    }
}
public sealed class NestedUser(NestedAccess access) : DotBlaze.Panel.Resources.Resource<User>
{
    public override string Slug => "users";
    public override Task<bool> CanView() => Task.FromResult(access.ParentAllowed);
    protected override Task<bool> CanViewRecord(User record) => Task.FromResult(false);
    protected override Task<bool> CanEdit(User record) => Task.FromResult(false);
    protected override Task<bool> CanAccessAsParent(User record) => Task.FromResult(true);
    public override IReadOnlyDictionary<string, PageRegistration> GetPages()
    {
        var pages = new Dictionary<string, PageRegistration>
        {
            ["index"] = Page.Route<ListRecords<NestedUser>>("/"),
            ["posts"] = Page.Route<ManageRelatedRecords<NestedUser, NestedPosts>>("/{record}/posts")
        };
        if (access.ParentRecordPage == "view") pages["view"] = Page.Route<ViewRecord<NestedUser>>("/{record}");
        if (access.ParentRecordPage == "edit") pages["edit"] = Page.Route<EditRecord<NestedUser>>("/{record}/edit");
        return pages;
    }
}
public sealed class NestedPosts : RelationManager<User, Post>
{
    public override string Relationship => "Posts";
    public override Type? RelatedResource => typeof(NestedPost);
}
public sealed class NestedPost(NestedAccess access) : DotBlaze.Panel.Resources.Resource<Post>
{
    public override Type? ParentResource => typeof(NestedUser);
    public override ParentResourceRegistration? GetParentResourceRegistration() => access.ReturnPage is { } page
        ? ParentResourceRegistration.Make<NestedUser>().Page(page) : base.GetParentResourceRegistration();
    public override Task<bool> CanView() => Task.FromResult(access.ChildAllowed);
    public override Task<bool> CanCreate() => Task.FromResult(true);
    protected override Task<bool> CanViewRecord(Post record) => Task.FromResult(true);
    protected override Task<bool> CanEdit(Post record) => Task.FromResult(true);
    protected override Task<bool> CanDelete(Post record) => Task.FromResult(true);
    public override Query<Post> GetQuery() => Post.Where(p => p.Title != "Relation only");
    public override Schema Form(Schema schema) => schema.Components(TextInput.Make("Title").Required(), TextInput.Make("Body").Required(), TextInput.Make("UserId").Numeric());
    public override Table<Post> Table(Table<Post> table) => table.Columns(TextColumn.Make("Title")).RecordActions(EditAction.Make(), DeleteAction.Make());
    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration>
    {
        ["index"] = Page.Route<ListRecords<NestedPost>>("/"),
        ["create"] = Page.Route<CreateRecord<NestedPost>>("/create"),
        ["edit"] = Page.Route<EditRecord<NestedPost>>("/{record}/edit"),
        ["tags"] = Page.Route<ManageRelatedRecords<NestedPost, NestedTags>>("/{record}/tags")
    };
}
public sealed class NestedTags : RelationManager<Post, Tag>
{
    public override string Relationship => "Tags";
    public override Type? RelatedResource => typeof(NestedTag);
}
public sealed class NestedTag : DotBlaze.Panel.Resources.Resource<Tag>
{
    public override Type? ParentResource => typeof(NestedPost);
    public override Task<bool> CanView() => Task.FromResult(true);
    public override Task<bool> CanCreate() => Task.FromResult(true);
    protected override Task<bool> CanEdit(Tag record) => Task.FromResult(true);
    public override Schema Form(Schema schema) => schema.Components(TextInput.Make("Name").Required());
    protected override Tag NewModel() => new() { UserId = (long)Auth.Id()! };
}

[Collection("app")]
public sealed class PanelNestedAuthorizationTest
{
    [Fact]
    public async Task Ancestor_view_any_is_enforced_on_live_when_the_parent_opts_out_of_record_permissions()
    {
        await using var app = new NestedAuthorizationApp(); await app.InitializeAsync();
        var browser = await app.SignUp("nest-auth@example.test");
        var (user, other, post) = await app.Run(async () =>
        {
            var user = await User.Where(u => u.Email == "nest-auth@example.test").FirstOrFail();
            var other = new User { Name = "Other", Email = "nest-other@example.test", Password = "unused" }; await other.Save();
            var post = new Post { Title = "Nested", Body = "Body", UserId = user.Id }; await post.Save();
            var hidden = new Post { Title = "Relation only", Body = "Body", UserId = user.Id }; await hidden.Save();
            return (user, other, post);
        });
        var root = $"/nest/users/{user.Id}/posts";
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"/nest/users/{other.Id}/posts/{post.Id}/edit")).StatusCode);
        var relation = await browser.GetStringAsync(root);
        Assert.Contains("Relation only", relation); // The manager uses its relationship query, not NestedPost.GetQuery().
        var edit = await LiveDriver.Find(browser, root + $"/{post.Id}/edit", "panel::resource-page");
        Assert.Equal(HttpStatusCode.OK, (await edit.Set(new Dictionary<string, object?> { ["Data.UserId"] = other.Id.ToString(), ["Data.Title"] = "Updated" }, ("Save", []))).StatusCode);
        Assert.Equal(user.Id, (await app.Run(() => Post.FindOrFail(post.Id))).UserId);
        var create = await LiveDriver.Find(browser, root + "/create", "panel::resource-page");
        Assert.Equal(HttpStatusCode.OK, (await create.Set(new Dictionary<string, object?> { ["Data.Title"] = "Created", ["Data.Body"] = "Body", ["Data.UserId"] = other.Id.ToString() }, ("Save", []))).StatusCode);
        Assert.Equal(user.Id, (await app.Run(() => Post.Where(p => p.Title == "Created").FirstOrFail())).UserId);
        edit = await LiveDriver.Find(browser, root + $"/{post.Id}/edit", "panel::resource-page");
        var manager = await LiveDriver.Find(browser, root, "panel::relation-manager");
        app.Access.ParentAllowed = false;
        Assert.Equal(HttpStatusCode.Forbidden, (await edit.Call("Save")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.Call("ApplySearch")).StatusCode);
        app.Access.ParentAllowed = true; app.Access.ChildAllowed = false;
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync(root + $"/{post.Id}/edit")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync(root)).StatusCode);
    }

    [Theory]
    [InlineData(null, "/nest/users")]
    [InlineData("view", "/nest/users/{id}?relation=Posts")]
    [InlineData("edit", "/nest/users/{id}/edit?relation=Posts")]
    public async Task Missing_relation_page_falls_back_to_parent_record_or_index(string? operation, string expected)
    {
        await using var app = new NestedAuthorizationApp();
        app.Access.ReturnPage = "missing"; app.Access.ParentRecordPage = operation;
        await app.InitializeAsync();
        var browser = await app.SignUp("nest-fallback@example.test");
        var user = await app.Run(() => User.Where(u => u.Email == "nest-fallback@example.test").FirstOrFail());
        var create = await LiveDriver.Find(browser, $"/nest/users/{user.Id}/posts/create", "panel::resource-page");
        Assert.Equal(HttpStatusCode.OK, (await create.Set(new Dictionary<string, object?> { ["Data.Title"] = "Fallback", ["Data.Body"] = "Body", ["Data.UserId"] = user.Id.ToString() }, ("Save", []))).StatusCode);
        Assert.Equal(expected.Replace("{id}", user.Id.ToString()), create.Effects.GetProperty("redirect").GetString());
    }

    [Fact]
    public async Task Multiple_ancestors_scope_many_to_many_children_and_create_attaches_them()
    {
        await using var app = new NestedAuthorizationApp(); await app.InitializeAsync();
        var browser = await app.SignUp("nest-deep@example.test");
        var (user, post, other, tag) = await app.Run(async () =>
        {
            var user = await User.Where(u => u.Email == "nest-deep@example.test").FirstOrFail();
            var post = new Post { Title = "One", Body = "Body", UserId = user.Id }; await post.Save();
            var other = new Post { Title = "Two", Body = "Body", UserId = user.Id }; await other.Save();
            var tag = new Tag { Name = "Nested tag", UserId = user.Id }; await tag.Save();
            await post.ManyToMany(p => p.Tags).Attach(tag.Id);
            return (user, post, other, tag);
        });
        var root = $"/nest/users/{user.Id}/posts/{post.Id}/tags";
        var edit = await LiveDriver.Find(browser, root + $"/{tag.Id}/edit", "panel::resource-page");
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"/nest/users/{user.Id}/posts/{other.Id}/tags/{tag.Id}/edit")).StatusCode);
        var create = await LiveDriver.Find(browser, root + "/create", "panel::resource-page");
        Assert.Equal(HttpStatusCode.OK, (await create.Set(new Dictionary<string, object?> { ["Data.Name"] = "Created tag" }, ("Save", []))).StatusCode);
        Assert.Equal(root, create.Effects.GetProperty("redirect").GetString());
        var tags = await app.Run(() => post.ManyToMany(p => p.Tags).Get());
        Assert.Contains(tags, t => t.Name == "Created tag");
        app.Access.ParentAllowed = false;
        Assert.Equal(HttpStatusCode.Forbidden, (await edit.Call("Save")).StatusCode);
    }
}
