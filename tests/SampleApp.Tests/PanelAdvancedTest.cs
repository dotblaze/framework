using System.Net;
using System.Text;
using System.Text.Json;
using DotBlaze;
using DotBlaze.Actions;
using DotBlaze.Forms.Components;
using DotBlaze.Panel;
using DotBlaze.Tables;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Models;
using SampleApp.Panel.Resources.Posts.Tables;
using Schema = DotBlaze.Schemas.Schema;

namespace SampleApp.Tests;

public sealed class AdvancedPanelApp : BlogApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            var options = (PanelOptions)services.Single(s => s.ServiceType == typeof(PanelOptions) && ((PanelOptions)s.ImplementationInstance!).IdValue == "admin").ImplementationInstance!;
            options.Resource<AdvancedPostResource>(); options.Resource<AdvancedUserResource>();
            services.AddScoped<AdvancedPostResource>(); services.AddScoped<AdvancedUserResource>();
        });
    }
}
public sealed class AdvancedPostResource : DotBlaze.Panel.Resources.Resource<Post>
{
    public override string Slug => "advanced-posts";
    public override Query<Post> GetQuery() => Post.Where(p => p.UserId == (long)Auth.Id()!);
    protected override Post NewModel() => new() { UserId = (long)Auth.Id()! };
    public override Schema Form(Schema schema) => schema.Components(TextInput.Make("Title").Required(),
        FileUpload.Make("Body").Multiple().MaxFiles(2).Disk("public"),
        Repeater.Make("Links").Cloneable().Schema(TextInput.Make("Label").Required(), Repeater.Make("Children").Cloneable().Schema(TextInput.Make("Name").Required())));
    public override Table<Post> Table(Table<Post> table) => PostsTable.Configure(table).ToolbarActions(
        ImportAction.Make().Importer<AdvancedImporter>().Queued("panel-test", "database"),
        ExportAction.Make().Exporter<SampleApp.Panel.Exports.PostExporter>().Queued("panel-test", "database"));
}
public sealed class AdvancedImporter : DotBlaze.Actions.Imports.Importer<Post>
{
    public override IReadOnlyList<DotBlaze.Actions.Imports.ImportColumn> GetColumns() => [DotBlaze.Actions.Imports.ImportColumn.Make("Title").RequiredMapping()];
}
public sealed class AdvancedUserResource : DotBlaze.Panel.Resources.Resource<User>
{
    public override string Slug => "advanced-users";
    public override Query<User> GetQuery() => User.Where(u => u.Id == (long)Auth.Id()!);
    public override Task<bool> CanView() => Task.FromResult(true);
    protected override Task<bool> CanEdit(User user) => Task.FromResult(user.Id == (long)Auth.Id()!);
    public override Schema Form(Schema schema) => schema.Components(TextInput.Make("Name"), Repeater.Make("Posts").Relationship().Cloneable().Schema(TextInput.Make("Title").Required(), TextInput.Make("Body").Required()));
}
[Collection("app")]
public sealed class PanelAdvancedTest(AdvancedPanelApp app) : IClassFixture<AdvancedPanelApp>
{
    public sealed class Group
    {
        public List<Entry> Entries { get; set; } = [];
    }
    public sealed class Entry
    {
        public decimal Amount { get; set; }
    }
    [Fact]
    public void Nested_repeater_converts_typed_values_and_strips_undeclared_fields()
    {
        var field = Repeater.Make("Groups").Schema(Repeater.Make("Entries").Schema(TextInput.Make("Amount").Numeric()));
        const string json = "[{\"Entries\":[{\"Amount\":\"12.5\",\"Admin\":true}]}]";
        var groups = Assert.IsType<List<Group>>(field.ConvertValue(json, typeof(List<Group>)));
        Assert.Equal(12.5m, groups[0].Entries[0].Amount);
        var stored = Assert.IsType<string>(field.ConvertValue(json, typeof(string)));
        Assert.DoesNotContain("Admin", stored);
        Assert.Equal(JsonValueKind.Array, JsonDocument.Parse(stored).RootElement[0].GetProperty("Entries").ValueKind);
    }
    [Fact]
    public async Task Nested_repeater_and_multiple_uploads_roundtrip_and_remove()
    {
        var browser = await app.SignUp("advanced-fields@example.test");
        var live = await LiveDriver.Find(browser, "/admin/advanced-posts/create", "panel::resource-page");
        await live.Set(new Dictionary<string, object?> { ["Data.Title"] = "Nested" });
        await live.Call("ModifyRepeater", "Links", "add");
        await live.Set(new Dictionary<string, object?> { ["RepeaterData.Links.0.Label"] = "Root" });
        await live.Call("ModifyRepeater", "Links__0__Children", "add");
        await live.Call("Save"); Assert.Contains("Name is required", live.Html);
        await live.Set(new Dictionary<string, object?> { ["RepeaterData.Links__0__Children.0.Name"] = "Leaf" });
        var first = await live.Upload("one.txt", "one"u8.ToArray(), "text/plain");
        var second = await live.Upload("two.txt", "two"u8.ToArray(), "text/plain");
        await live.Set(new Dictionary<string, object?> { ["MultipleUploads.Body"] = new[] { first, second, first } });
        await live.Call("Save"); Assert.Contains("Upload at most 2 files", live.Html);
        await app.AssertDatabaseMissing("posts", new { title = "Nested" });
        await live.Set(new Dictionary<string, object?> { ["MultipleUploads.Body"] = new[] { first, second } });
        await live.Call("ModifyRepeater", "Links", "clone", 0);
        Assert.Equal(HttpStatusCode.OK, (await live.Call("Save")).StatusCode);
        Assert.True(live.Effects.TryGetProperty("redirect", out _), live.Html);
        var post = await app.Run(() => Post.Where(p => p.Title == "Nested").FirstOrFail());
        var paths = JsonSerializer.Deserialize<string[]>(post.Body)!; Assert.Equal(2, paths.Length);
        Assert.Equal("Leaf", JsonDocument.Parse(post.Links).RootElement[1].GetProperty("Children")[0].GetProperty("Name").GetString());
        var edit = await LiveDriver.Find(browser, $"/admin/advanced-posts/{post.Id}/edit", "panel::resource-page");
        await edit.Set(new Dictionary<string, object?> { ["Data.Body"] = "[\"private/forged.bin\"]" });
        await edit.Call("Save"); Assert.Contains("storage paths cannot be supplied", edit.Html);
        await edit.Set(new Dictionary<string, object?> { ["Data.Body"] = post.Body });
        await edit.Call("RemoveUpload", "Body", 0); await edit.Call("Save");
        Assert.Single(JsonSerializer.Deserialize<string[]>((await app.Run(() => Post.FindOrFail(post.Id))).Body)!);
    }
    [Fact]
    public async Task Relationship_repeater_creates_updates_deletes_and_rejects_foreign_keys()
    {
        var browser = await app.SignUp("advanced-relations@example.test");
        var user = await app.Run(() => User.Where(u => u.Email == "advanced-relations@example.test").FirstOrFail());
        var live = await LiveDriver.Find(browser, $"/admin/advanced-users/{user.Id}/edit", "panel::resource-page");
        await live.Call("ModifyRepeater", "Posts", "add");
        await live.Set(new Dictionary<string, object?> { ["RepeaterData.Posts.0.Title"] = "Related", ["RepeaterData.Posts.0.Body"] = "Text" });
        Assert.Equal(HttpStatusCode.OK, (await live.Call("Save")).StatusCode);
        Assert.True(live.Effects.TryGetProperty("redirect", out _), live.Html);
        var post = await app.Run(() => Post.Where(p => p.Title == "Related").FirstOrFail()); Assert.Equal(user.Id, post.UserId);
        var edit = await LiveDriver.Find(browser, $"/admin/advanced-users/{user.Id}/edit", "panel::resource-page");
        await edit.Set(new Dictionary<string, object?> { ["RepeaterData.Posts.0.__key"] = "99999999", ["Data.Name"] = "Must rollback" });
        Assert.Equal(HttpStatusCode.Forbidden, (await edit.Call("Save")).StatusCode);
        Assert.NotEqual("Must rollback", (await app.Run(() => User.FindOrFail(user.Id))).Name);
        edit = await LiveDriver.Find(browser, $"/admin/advanced-users/{user.Id}/edit", "panel::resource-page");
        await edit.Call("ModifyRepeater", "Posts", "clone", 0); await edit.Call("Save");
        Assert.Equal(2, await app.Run(() => Post.Where(p => p.UserId == user.Id).Count()));
        edit = await LiveDriver.Find(browser, $"/admin/advanced-users/{user.Id}/edit", "panel::resource-page");
        await edit.Call("ModifyRepeater", "Posts", "delete", 0); await edit.Call("Save");
        Assert.Equal(1, await app.Run(() => Post.Where(p => p.UserId == user.Id).Count()));
    }
    [Fact]
    public async Task Database_queue_exports_and_rechecks_revoked_access()
    {
        var browser = await app.SignUp("advanced-queue@example.test");
        var user = await app.Run(() => User.Where(u => u.Email == "advanced-queue@example.test").FirstOrFail());
        await app.Run(async () => { await new Post { UserId = user.Id, Title = "Queued export", Body = "[]" }.Save(); });
        var live = await LiveDriver.Find(browser, "/admin/advanced-posts", "panel::resource-page");
        await live.Call("MountAction", "export"); await live.Call("ConfirmAction");
        Assert.Contains("Transfer queued", live.Html);
        var id = live.Data["Transfers"]!.AsArray().Last()!.GetValue<string>();
        Assert.True(await app.Run(() => Facade.Resolve<Worker>().RunNext("panel-test", "database")));
        live = await LiveDriver.Find(browser, "/admin/advanced-posts", "panel::resource-page");
        Assert.Contains(id, live.Data["Transfers"]!.ToJsonString());
        await live.Call("CheckTransfer", id);
        Assert.Contains("Export ready", live.Html);
        Assert.Contains("Queued export", Encoding.UTF8.GetString(Convert.FromBase64String(live.Effects.GetProperty("download").GetProperty("content").GetString()!)));
        await live.Call("MountAction", "import");
        var csv = await live.Upload("input.csv", "Title\nQueued import\n\"\"\n"u8.ToArray(), "text/csv");
        await live.Set(new { ImportFile = csv }); await live.Call("PreviewImport"); await live.Call("ConfirmAction");
        var importId = live.Data["Transfers"]!.AsArray().Last()!.GetValue<string>();
        Assert.True(await app.Run(() => Facade.Resolve<Worker>().RunNext("panel-test", "database")));
        await live.Call("CheckTransfer", importId); Assert.Contains("Imported 1 rows; 1 failed", live.Html);
        await app.AssertDatabaseHas("posts", new { title = "Queued import", user_id = user.Id });
        await live.Call("MountAction", "export"); await live.Call("ConfirmAction");
        var revoked = live.Data["Transfers"]!.AsArray().Last()!.GetValue<string>();
        await app.Run(async () => { var current = await User.FindOrFail(user.Id); current.EmailVerifiedAt = null; await current.Save(); });
        Assert.True(await app.Run(() => Facade.Resolve<Worker>().RunNext("panel-test", "database")));
        Assert.Equal(HttpStatusCode.Forbidden, (await live.Call("CheckTransfer", revoked)).StatusCode);
    }
}
