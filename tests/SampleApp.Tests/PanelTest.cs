using System.Net;
using System.Linq.Expressions;
using DotBlaze;
using DotBlaze.Panel;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Models;

namespace SampleApp.Tests;

[Collection("app")]
public class PanelTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public void Primary_color_accepts_css_colors_and_rejects_injection()
    {
        Assert.Equal("#6366f1", DotBlaze.Panel.Panel.Make().PrimaryColor("#6366f1").PrimaryColorValue);
        Assert.Equal("oklch(0.6 0.2 260)", DotBlaze.Panel.Panel.Make().PrimaryColor("oklch(0.6 0.2 260)").PrimaryColorValue);
        Assert.Throws<ArgumentException>(() => DotBlaze.Panel.Panel.Make().PrimaryColor("red; } body { display: none"));
        Assert.Throws<ArgumentException>(() => DotBlaze.Panel.Panel.Make().PrimaryColor("#fff</style><script>"));
    }

    [Fact]
    public async Task Panel_pages_use_the_singular_model_label()
    {
        Assert.Equal("Post", new SampleApp.Panel.Resources.Posts.PostResource().ModelLabel);
        Assert.Equal("Denied", new DeniedResource().ModelLabel);
        var browser = await app.SignUp("panel-label@example.test");
        var form = await browser.GetStringAsync("/admin/posts/create");
        Assert.Contains("Create Post", form);
        Assert.Contains("--fi-primary", await browser.GetStringAsync("/admin/assets/panel.css"));
    }

    [Fact]
    public async Task Crud_validates_encodes_and_ignores_undeclared_fields()
    {
        var browser = await app.SignUp("panel-crud@example.test");
        var home = await browser.GetStringAsync("/admin");
        Assert.Contains("Sample workspace", home);
        Assert.Contains("/admin/posts", home);
        Assert.Contains("--ui-accent", await browser.GetStringAsync("/admin/assets/ui.css"));
        Assert.Contains(".sidebar", await browser.GetStringAsync("/admin/assets/panel.css"));
        var form = await browser.GetStringAsync("/admin/posts/create");
        Assert.Contains("ui-control", form);
        Assert.DoesNotContain("<x-ui.", form);
        Assert.Contains("name=\"Title\"", form);

        var invalid = await browser.Submit("/admin/posts/create", "/admin/posts/create", new() { ["Title"] = "", ["Body"] = "Keep this input" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
        var errors = await invalid.Content.ReadAsStringAsync();
        Assert.Contains("Title is required", errors);
        Assert.Contains("Keep this input", errors);
        await app.AssertDatabaseMissing("posts", new { body = "Keep this input" });

        var tooLong = await browser.Submit("/admin/posts/create", "/admin/posts/create", new() {
            ["Title"] = new string('x', 256), ["Body"] = "Too long"
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tooLong.StatusCode);
        await app.AssertDatabaseMissing("posts", new { body = "Too long" });

        var created = await browser.Submit("/admin/posts/create", "/admin/posts/create", new() {
            ["Title"] = "<script>alert(1)</script>", ["Body"] = "Panel body", ["UserId"] = "999999", ["Id"] = "999999"
        });
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        Assert.Equal("/admin/posts", created.Location());
        // By title: Oracle cannot compare the NCLOB body column with "=".
        var post = await app.Run(() => Post.Where(p => p.Title == "<script>alert(1)</script>").FirstOrFail());
        Assert.Equal("Panel body", post.Body);
        var owner = await app.Run(() => User.Where(u => u.Email == "panel-crud@example.test").FirstOrFail());
        Assert.Equal(owner.Id, post.UserId);
        Assert.NotEqual(999999, post.Id);
        var list = await browser.GetStringAsync("/admin/posts");
        Assert.Contains("&lt;script&gt;", list);
        Assert.DoesNotContain("<script>alert(1)</script>", list);
        Assert.Contains("Record created", list);
        Assert.DoesNotContain("<x-ui.", list);

        var editPage = await browser.GetAsync($"/admin/posts/{post.Id}/edit");
        Assert.True(editPage.IsSuccessStatusCode, await editPage.Content.ReadAsStringAsync());
        var updated = await browser.Submit($"/admin/posts/{post.Id}/edit", $"/admin/posts/{post.Id}/edit", new() {
            ["Title"] = "Updated through panel", ["Body"] = "Edited panel body", ["UserId"] = "999999"
        });
        Assert.Equal("/admin/posts", updated.Location());
        await app.AssertDatabaseHas("posts", new { id = post.Id, title = "Updated through panel", user_id = owner.Id });
        var confirmation = await browser.GetStringAsync($"/admin/posts/{post.Id}/delete");
        Assert.Contains("Delete this record?", confirmation);
        await app.AssertDatabaseHas("posts", new { id = post.Id });
        var deleted = await browser.Submit($"/admin/posts/{post.Id}/delete", $"/admin/posts/{post.Id}/delete", []);
        Assert.Equal("/admin/posts", deleted.Location());
        await app.AssertDatabaseMissing("posts", new { id = post.Id });
    }

    [Fact]
    public async Task Requests_enforce_auth_access_csrf_and_record_scope()
    {
        Assert.Equal("/admin/login", (await app.Browser().GetAsync("/admin")).Location());
        var unverified = app.Browser();
        await unverified.Submit("/register", "/register", BlogApp.Registration("panel-unverified@example.test"));
        Assert.Equal(HttpStatusCode.Forbidden, (await unverified.GetAsync("/admin")).StatusCode);
        var owner = await app.SignUp("panel-owner@example.test");
        await owner.Submit("/admin/posts/create", "/admin/posts/create", new() { ["Title"] = "Private panel post", ["Body"] = "Private body" });
        var post = await app.Run(() => Post.Where(p => p.Title == "Private panel post").FirstOrFail());
        var stranger = await app.SignUp("panel-stranger@example.test");
        Assert.DoesNotContain("Private panel post", await stranger.GetStringAsync("/admin/posts"));
        foreach (var action in new[] { "edit", "delete" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/admin/posts/{post.Id}/{action}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await stranger.Submit("/admin/posts/create", $"/admin/posts/{post.Id}/{action}", new() { ["Title"] = "Stolen", ["Body"] = "Stolen" })).StatusCode);
            Assert.Equal((HttpStatusCode)419, (await owner.PostAsync($"/admin/posts/{post.Id}/{action}", new FormUrlEncodedContent([]))).StatusCode);
        }
        Assert.Equal((HttpStatusCode)419, (await owner.PostAsync("/admin/posts/create", new FormUrlEncodedContent([]))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync("/admin/posts/999999/edit")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync("/admin/not-registered")).StatusCode);
        await app.AssertDatabaseHas("posts", new { id = post.Id, title = "Private panel post" });
    }

    [Fact]
    public async Task Search_sort_and_pagination_use_scoped_records_and_validate_query_input()
    {
        var browser = await app.SignUp("panel-query@example.test");
        await app.Run(async () => {
            var user = await User.Where(u => u.Email == "panel-query@example.test").FirstOrFail();
            for (var i = 0; i < 17; i++) await new Post { UserId = user.Id, Title = $"Panel item {i:D2}", Body = "Searchable" }.Save();
        });
        var first = await browser.GetStringAsync("/admin/posts?sort=Title&direction=asc");
        Assert.Contains("17 records", first);
        Assert.Contains("Panel item 00", first);
        Assert.DoesNotContain("Panel item 16", first);
        var second = await browser.GetStringAsync("/admin/posts?sort=Title&direction=asc&page=2");
        Assert.Contains("Panel item 16", second);
        Assert.DoesNotContain("Panel item 00", second);
        var search = await browser.GetStringAsync("/admin/posts?search=Panel%20item%2016");
        Assert.Contains("1 records", search);
        Assert.DoesNotContain("Panel item 00", search);
        var desc = await browser.GetStringAsync("/admin/posts?sort=Title&direction=desc");
        Assert.True(desc.IndexOf("Panel item 16", StringComparison.Ordinal) < desc.IndexOf("Panel item 15", StringComparison.Ordinal));
        foreach (var query in new[] { "sort=UserId", "direction=bad", "page=-1", "page=2147483647", "search=" + new string('a', 201) })
            Assert.Equal(HttpStatusCode.BadRequest, (await browser.GetAsync("/admin/posts?" + query)).StatusCode);
    }

    [Fact]
    public async Task Default_panel_and_resource_permissions_deny_access()
    {
        Assert.False(await new PanelOptions().CanAccess(new DefaultHttpContext()));
        var resource = new DeniedResource();
        Assert.False(await resource.CanView());
        Assert.False(await resource.CanCreate());
    }

    sealed class DeniedResource : Resource<Post>
    {
        public override string Slug => "denied";
        public override string Label => "Denied";
        protected override Expression<Func<Post, long>> Key => p => p.Id;
        protected override Query<Post> Query() => Post.Query();
    }
}
