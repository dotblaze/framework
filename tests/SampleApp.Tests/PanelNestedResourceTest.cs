using System.Net;
using DotBlaze;
using SampleApp.Models;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class PanelNestedResourceTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Relation_pages_link_to_full_child_pages_and_save_returns_to_parent()
    {
        var browser = await app.SignUp("nested-example@example.test");
        var owner = await app.Run(() => User.Where(u => u.Email == "nested-example@example.test").FirstOrFail());
        var root = $"/admin/authors/{owner.Id}";
        var list = await browser.GetStringAsync(root + "/posts");
        Assert.Contains($"href=\"{root}/author-posts/create\"", list);
        Assert.DoesNotContain("href=\"/admin/author-posts", list);
        var create = await LiveDriver.Find(browser, root + "/author-posts/create", "panel::resource-page");
        Assert.Contains($"href=\"{root}/posts\"", await browser.GetStringAsync(root + "/author-posts/create"));
        Assert.Equal(HttpStatusCode.OK, (await create.Set(new Dictionary<string, object?> { ["Data.Title"] = "Nested post", ["Data.Body"] = "Full page content" }, ("Save", []))).StatusCode);
        Assert.Equal(root + "/posts", create.Effects.GetProperty("redirect").GetString());
        var post = await app.Run(() => Post.Where(p => p.Title == "Nested post").FirstOrFail());
        Assert.Equal(owner.Id, post.UserId);
        list = await browser.GetStringAsync(root + "/posts");
        Assert.Contains($"href=\"{root}/author-posts/{post.Id}/edit\"", list);
        var embedded = await browser.GetStringAsync(root + "/edit");
        Assert.Contains($"href=\"{root}/author-posts/{post.Id}/edit\"", embedded);
        var edit = await LiveDriver.Find(browser, root + $"/author-posts/{post.Id}/edit", "panel::resource-page");
        Assert.Equal(HttpStatusCode.OK, (await edit.Set(new Dictionary<string, object?> { ["Data.Title"] = "Nested updated", ["Data.Body"] = "Full page content" }, ("Save", []))).StatusCode);
        Assert.Equal(root + "/posts", edit.Effects.GetProperty("redirect").GetString());
        Assert.Contains("Nested updated", await browser.GetStringAsync(root + $"/author-posts/{post.Id}"));
    }

    [Fact]
    public async Task Wrong_parent_locked_identity_and_revoked_ancestor_access_are_rejected()
    {
        var browser = await app.SignUp("nested-owner@example.test");
        await app.SignUp("nested-other@example.test");
        var (owner, other) = await app.Run(async () => (
            await User.Where(u => u.Email == "nested-owner@example.test").FirstOrFail(),
            await User.Where(u => u.Email == "nested-other@example.test").FirstOrFail()));
        var (post, foreign) = await app.Run(async () =>
        {
            var post = new Post { Title = "Owned nested", Body = "Body", UserId = owner.Id }; await post.Save();
            var foreign = new Post { Title = "Foreign nested", Body = "Body", UserId = other.Id }; await foreign.Save();
            return (post, foreign);
        });
        var root = $"/admin/authors/{owner.Id}/author-posts";
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(root + $"/{foreign.Id}/edit")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"/admin/authors/{other.Id}/author-posts/{post.Id}/edit")).StatusCode);
        var edit = await LiveDriver.Find(browser, root + $"/{post.Id}/edit", "panel::resource-page");
        Assert.NotEqual(HttpStatusCode.OK, (await edit.Set(new { ParentRecords = new { parent_authors = other.Id.ToString() } })).StatusCode);
        edit = await LiveDriver.Find(browser, root + $"/{post.Id}/edit", "panel::resource-page");
        await app.Run(async () => { post.UserId = other.Id; await post.Save(); });
        Assert.NotEqual(HttpStatusCode.OK, (await edit.Call("Save")).StatusCode);
        var create = await LiveDriver.Find(browser, root + "/create", "panel::resource-page");
        await app.Run(async () => { owner.EmailVerifiedAt = null; await owner.Save(); });
        Assert.NotEqual(HttpStatusCode.OK, (await create.Call("Save")).StatusCode);
    }
}
