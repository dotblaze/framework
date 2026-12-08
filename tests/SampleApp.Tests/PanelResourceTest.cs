using System.Linq.Expressions;
using System.Net;
using DotBlaze;
using DotBlaze.Panel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Models;

namespace SampleApp.Tests;

public sealed class SelectPanelApp : BlogApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            var options = (DotBlaze.Panel.Panel)services.Single(s => s.ServiceType == typeof(PanelOptions) && ((PanelOptions)s.ImplementationInstance!).IdValue == "admin").ImplementationInstance!;
            options.UseEsm().LoginRouteSlug("sign-in");
            options.Resource<SelectPostResource>();
            services.AddScoped<SelectPostResource>();
        });
    }
}

/// <summary>A second resource needs no new controller or view; edit/delete remain denied by default.</summary>
public sealed class SelectPostResource : Resource<Post>
{
    public override string Slug => "select-posts";
    public override string Label => "Select posts";
    protected override Expression<Func<Post, long>> Key => p => p.Id;
    public SelectPostResource()
    {
        AddField(p => p.Title, "Title", required: true);
        AddField(p => p.Body, "Body", FieldKind.Select, required: true,
            options: new Dictionary<string, string> { ["draft"] = "Draft", ["published"] = "Published" });
        AddColumn(p => p.Title, "Title");
    }
    public override Task<bool> CanView() => Task.FromResult(true);
    public override Task<bool> CanCreate() => Task.FromResult(true);
    protected override Query<Post> Query() => Post.Where(p => p.UserId == (long)Auth.Id()!);
    protected override Post NewModel() => new() { UserId = (long)Auth.Id()! };
}

[Collection("app")]
public class PanelResourceTest(SelectPanelApp app) : IClassFixture<SelectPanelApp>
{
    [Fact]
    public async Task Second_resource_reuses_views_validates_select_and_enforces_default_operation_denials()
    {
        var browser = await app.SignUp("panel-select@example.test");
        using var guest = app.Browser();
        Assert.Equal("/admin/sign-in", (await guest.GetAsync("/admin")).Location());
        Assert.Contains("type=\"module\" src=\"/admin/assets/panel.esm.js", await guest.GetStringAsync("/admin/sign-in"));
        var form = await browser.GetStringAsync("/admin/select-posts/create");
        Assert.Contains("type=\"module\" src=\"/admin/assets/panel.esm.js?v=", form);
        Assert.DoesNotContain("/assets/panel.bundle.js", form);
        Assert.Contains("<select", form);
        Assert.Contains("Published", form);
        var invalid = await browser.Submit("/admin/select-posts/create", "/admin/select-posts/create", new() { ["Title"] = "Select test", ["Body"] = "forged" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
        Assert.Contains("Choose an available option", await invalid.Content.ReadAsStringAsync());
        await app.AssertDatabaseMissing("posts", new { title = "Select test" });
        var created = await browser.Submit("/admin/select-posts/create", "/admin/select-posts/create", new() { ["Title"] = "Select test", ["Body"] = "draft" });
        Assert.Equal("/admin/select-posts", created.Location());
        var post = await app.Run(() => Post.Where(p => p.Title == "Select test").FirstOrFail());
        var list = await browser.GetStringAsync("/admin/select-posts");
        Assert.DoesNotContain($"/{post.Id}/edit", list);
        Assert.DoesNotContain($"/{post.Id}/delete", list);
        foreach (var action in new[] { "edit", "delete" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync($"/admin/select-posts/{post.Id}/{action}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await browser.Submit("/admin/select-posts/create", $"/admin/select-posts/{post.Id}/{action}", new() { ["Title"] = "Changed", ["Body"] = "published" })).StatusCode);
        }
        await app.AssertDatabaseHas("posts", new { id = post.Id, body = "draft" });
    }
}
