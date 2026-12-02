using System.Net;
using System.Text.RegularExpressions;
using DotBlaze;
using DotBlaze.Forms.Components;
using DotBlaze.Panel;
using DotBlaze.Panel.Contracts;
using DotBlaze.Panel.Resources.Pages;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using SampleApp.Models;
using Schema = DotBlaze.Schemas.Schema;

namespace SampleApp.Tests;

public sealed class ProbePlugin : IPlugin
{
    public int Boots;
    public string GetId() => "probe";
    public void Register(DotBlaze.Panel.Panel panel) => panel.Resources(typeof(FailurePostResource));
    public Task Boot(PanelContext context)
    {
        Assert.Equal("probe", context.Panel!.IdValue);
        Interlocked.Increment(ref Boots);
        return Task.CompletedTask;
    }
}
public sealed class FailurePanelApp : BlogApp
{
    public ProbePlugin Plugin { get; } = new();
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.AddPanel(DotBlaze.Panel.Panel.Make()
            .Id("probe").Path("probe").Access(_ => Task.FromResult(Auth.Check())).Plugin(Plugin)));
    }
}
public sealed class FailurePostResource : DotBlaze.Panel.Resources.Resource<Post>
{
    public override DotBlaze.Tables.Table<Post> Table(DotBlaze.Tables.Table<Post> table) => table.ToolbarActions(
        DotBlaze.Actions.ExportAction.Make().Exporter<SampleApp.Panel.Exports.PostExporter>().Authorize(_ => Task.FromResult(false)));
    public override Schema Form(Schema schema) => schema.Components(TextInput.Make("Title").Required(), FileUpload.Make("CoverPath").Image().Required().Disk("public").Directory("panel-rollback"));
    protected override Post NewModel() => new() { UserId = (long)Auth.Id()!, Body = "Failure fixture" };
    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration>
    { ["index"] = Page.Route<ListRecords<FailurePostResource>>("/"), ["create"] = Page.Route<FailureCreate>("/create") };
}
public sealed class FailureCreate : CreateRecord<FailurePostResource>
{
    public override Task AfterSave(object record) => ((Post)record).Title == "Rollback upload"
        ? throw new InvalidOperationException("Test transaction rollback.") : Task.CompletedTask;
}

[Collection("app")]
public sealed class PanelFailureTest(FailurePanelApp app) : IClassFixture<FailurePanelApp>
{
    static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
    [Fact]
    public async Task Failed_after_save_rolls_back_database_and_new_upload()
    {
        var browser = await app.SignUp("panel-rollback@example.test");
        var before = await app.Run(() => Storage.Disk("public").Files("panel-rollback"));
        var live = await LiveDriver.Find(browser, "/probe/posts/create", "panel::resource-page");
        var token = await live.Upload("cover.png", Png, "image/png");
        await live.Set(new Dictionary<string, object?> { ["Data.Title"] = "Rollback upload", ["Uploads.CoverPath"] = token });
        Assert.Equal(HttpStatusCode.InternalServerError, (await live.Call("Save")).StatusCode);
        await app.AssertDatabaseMissing("posts", new { title = "Rollback upload" });
        var after = await app.Run(() => Storage.Disk("public").Files("panel-rollback"));
        Assert.Equal(before.Order(), after.Order());
        // The signed temporary file is retained so retrying after a database failure still works.
        await live.Set(new Dictionary<string, object?> { ["Data.Title"] = "Retry upload" });
        Assert.Equal(HttpStatusCode.OK, (await live.Call("Save")).StatusCode);
        await app.AssertDatabaseHas("posts", new { title = "Retry upload" });
    }
    [Fact]
    public async Task Multipart_upload_works_and_plugin_boots_once_per_request()
    {
        var browser = await app.SignUp("panel-multipart@example.test");
        var boots = app.Plugin.Boots;
        var html = await browser.GetStringAsync("/probe/posts/create");
        Assert.Equal(boots + 1, app.Plugin.Boots);
        var token = WebUtility.HtmlDecode(Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
        using var data = new MultipartFormDataContent();
        data.Add(new StringContent(token), "__RequestVerificationToken");
        data.Add(new StringContent("Multipart upload"), "Title");
        var file = new ByteArrayContent(Png); file.Headers.ContentType = new("image/png");
        data.Add(file, "CoverPath", "../../cover.html");
        Assert.Equal(HttpStatusCode.Redirect, (await browser.PostAsync("/probe/posts/create", data)).StatusCode);
        Assert.Equal(boots + 2, app.Plugin.Boots);
        var post = await app.Run(() => Post.Where(p => p.Title == "Multipart upload").FirstOrFail());
        Assert.StartsWith("panel-rollback/", post.CoverPath);
        Assert.EndsWith(".png", post.CoverPath);
        var table = await LiveDriver.Find(browser, "/probe/posts", "panel::resource-page");
        Assert.Equal(HttpStatusCode.Forbidden, (await table.Call("MountAction", "export")).StatusCode);
    }
}
