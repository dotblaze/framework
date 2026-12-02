using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using DotBlaze;
using DotBlaze.Actions;
using DotBlaze.Actions.Exports;
using DotBlaze.Forms.Components;
using SampleApp.Models;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class PanelFeaturesTest(BlogApp app) : IClassFixture<BlogApp>
{
    static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
    Task<User> UserFor(string email) => app.Run(() => User.Where(u => u.Email == email).FirstOrFail());
    Task<Post> CreatePost(long owner, string title) => app.Run(async () => { var post = new Post { UserId = owner, Title = title, Body = "Body" }; await post.Save(); return post; });
    static byte[] Download(LiveDriver live) => Convert.FromBase64String(live.Effects.GetProperty("download").GetProperty("content").GetString()!);

    [Fact]
    public async Task Panel_migration_defaults_and_pivot_cascades_work_across_providers()
    {
        await app.SignUp("panel-migration@example.test");
        var owner = await UserFor("panel-migration@example.test");
        await app.Run(async () =>
        {
            // Omit links to exercise the SQL default rather than the model initializer.
            var postId = await DB.Table("posts").InsertGetId(new { user_id = owner.Id, title = "Migration default", body = "Body" });
            Assert.Equal("[]", await DB.Table("posts").Where("id", postId).Value("links"));
            var tagId = await DB.Table("tags").InsertGetId(new { user_id = owner.Id, name = "Migration tag" });
            await DB.Table("post_tag").Insert(new { post_id = postId, tag_id = tagId });
            await DB.Table("posts").Where("id", postId).Delete();
            Assert.Equal(0, await DB.Table("post_tag").Where("tag_id", tagId).Count());
            Assert.Equal(1, await DB.Table("tags").Where("id", tagId).Count());
            postId = await DB.Table("posts").InsertGetId(new { user_id = owner.Id, title = "Second post", body = "Body" });
            await DB.Table("post_tag").Insert(new { post_id = postId, tag_id = tagId });
            await DB.Table("tags").Where("id", tagId).Delete();
            Assert.Equal(0, await DB.Table("post_tag").Where("post_id", postId).Count());
            Assert.Equal(1, await DB.Table("posts").Where("id", postId).Count());
            await DB.Table("users").Where("id", owner.Id).Delete();
            Assert.Equal(0, await DB.Table("posts").Where("id", postId).Count());
        });
    }

    [Fact]
    public async Task Repeater_and_upload_validate_and_persist_only_declared_values()
    {
        var browser = await app.SignUp("panel-fields@example.test");
        var live = await LiveDriver.Find(browser, "/admin/posts/create", "panel::resource-page");
        await live.Set(new Dictionary<string, object?> { ["Data.Title"] = "Complex form", ["Data.Body"] = "Content" });
        Assert.Equal(HttpStatusCode.OK, (await live.Call("ModifyRepeater", "Links", "add")).StatusCode);
        await live.Set(new Dictionary<string, object?> { ["RepeaterData.Links.0.Label"] = "Documentation" });
        await live.Call("Save");
        Assert.Contains("Item 1: Url is required", live.Html);
        await app.AssertDatabaseMissing("posts", new { title = "Complex form" });
        await live.Set(new Dictionary<string, object?> { ["RepeaterData.Links.0.Url"] = "https://example.test/docs", ["RepeaterData.Links.0.Admin"] = "true" });
        await live.Call("ModifyRepeater", "Links", "clone", 0);
        await live.Set(new Dictionary<string, object?> { ["RepeaterData.Links.1.Label"] = "Second" });
        await live.Call("ModifyRepeater", "Links", "move", 1, 0);
        await live.Set(new Dictionary<string, object?> { ["Data.CoverPath"] = "other-user/private.png" });
        await live.Call("Save");
        Assert.Contains("storage paths cannot be supplied", live.Html);
        var malicious = await live.Upload("image.png", "<script>attack()</script>"u8.ToArray(), "image/png");
        await live.Set(new Dictionary<string, object?> { ["Data.CoverPath"] = "", ["Uploads.CoverPath"] = malicious });
        await live.Call("Save");
        Assert.Contains("Upload a PNG", live.Html);
        var image = await live.Upload("../../cover.html", Png, "image/png");
        await live.Set(new Dictionary<string, object?> { ["Uploads.CoverPath"] = image });
        Assert.Equal(HttpStatusCode.OK, (await live.Call("Save")).StatusCode);
        Assert.Equal("/admin/posts", live.Effects.GetProperty("redirect").GetString());
        var post = await app.Run(() => Post.Where(p => p.Title == "Complex form").FirstOrFail());
        Assert.StartsWith("covers/", post.CoverPath);
        Assert.EndsWith(".png", post.CoverPath);
        Assert.Equal(Png, await browser.GetByteArrayAsync("/storage/" + post.CoverPath));
        using var rows = JsonDocument.Parse(post.Links);
        Assert.Equal("Second", rows.RootElement[0].GetProperty("Label").GetString());
        Assert.False(rows.RootElement[0].TryGetProperty("Admin", out _));
        var edit = await LiveDriver.Find(browser, $"/admin/posts/{post.Id}/edit", "panel::resource-page");
        await edit.Call("ModifyRepeater", "Links", "delete", 0);
        await edit.Call("Save");
        var saved = await app.Run(() => Post.FindOrFail(post.Id));
        Assert.Equal(post.CoverPath, saved.CoverPath);
        Assert.Single(JsonDocument.Parse(saved.Links).RootElement.EnumerateArray());
    }

    [Fact]
    public async Task Import_mapping_partial_failures_and_filtered_Csv_Xlsx_exports_work()
    {
        var browser = await app.SignUp("panel-transfer@example.test");
        var stranger = await app.SignUp("panel-transfer-other@example.test");
        var other = await UserFor("panel-transfer-other@example.test");
        await CreatePost(other.Id, "Imported secret");
        var live = await LiveDriver.Find(browser, "/admin/posts", "panel::resource-page");
        await live.Call("MountAction", "import");
        var csv = await live.Upload("posts.csv", Encoding.UTF8.GetBytes("Heading,Content\r\n\"Imported, one\",\"Line one\r\nLine two\"\r\n,Missing title\r\n=Imported formula,Safe text\r\n"), "text/csv");
        await live.Set(new { ImportFile = csv });
        await live.Call("PreviewImport");
        Assert.Contains("3 rows", live.Html);
        await live.Set(new { ColumnMapping = new Dictionary<string, string> { ["Title"] = "Heading", ["Body"] = "Content", ["UserId"] = "Heading" } });
        await live.Call("ConfirmAction");
        Assert.Contains("Invalid column mapping", live.Html);
        await live.Set(new { ColumnMapping = new Dictionary<string, string> { ["Title"] = "Heading", ["Body"] = "Content" } });
        Assert.Equal(HttpStatusCode.OK, (await live.Call("ConfirmAction")).StatusCode);
        Assert.Contains("Imported 2 rows; 1 failed", live.Html);
        Assert.Contains("Title is required", Encoding.UTF8.GetString(Download(live)));
        await app.AssertDatabaseHas("posts", new { title = "Imported, one", body = "Line one\r\nLine two" });
        await live.Set(new { Search = "Imported" });
        await live.Call("MountAction", "export");
        await live.Call("ConfirmAction");
        var exported = Encoding.UTF8.GetString(Download(live));
        Assert.Contains("Imported, one", exported);
        Assert.Contains("'=Imported formula", exported);
        Assert.DoesNotContain("Imported secret", exported);
        await live.Call("MountAction", "export");
        await live.Set(new { ExportFormat = "xlsx", ExportColumnNames = new[] { "Title" } });
        await live.Call("ConfirmAction");
        using var zip = new ZipArchive(new MemoryStream(Download(live)));
        using var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var sheet = await reader.ReadToEndAsync();
        Assert.Contains("inlineStr", sheet);
        Assert.DoesNotContain("<f>", sheet);
        Assert.DoesNotContain("Imported secret", sheet);
        Assert.Contains("=Imported formula", sheet);
    }

    [Fact]
    public async Task Tenancy_scopes_routes_creates_exports_and_revoked_live_snapshots()
    {
        var browser = await app.SignUp("panel-tenant@example.test");
        await app.SignUp("panel-tenant-other@example.test");
        var owner = await UserFor("panel-tenant@example.test");
        var other = await UserFor("panel-tenant-other@example.test");
        var secret = await CreatePost(other.Id, "Other tenant secret");
        Assert.Contains("Choose a tenant", await browser.GetStringAsync("/workspace"));
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync($"/workspace/{other.Id}/posts")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"/workspace/{owner.Id}/posts/{secret.Id}/edit")).StatusCode);
        var live = await LiveDriver.Find(browser, $"/workspace/{owner.Id}/posts/create", "panel::resource-page");
        Assert.Equal(HttpStatusCode.Forbidden, (await live.Set(new { TenantKey = other.Id.ToString() })).StatusCode);
        await live.Set(new { Data = new Dictionary<string, string> { ["Title"] = "Tenant created", ["Body"] = "Tenant body", ["UserId"] = other.Id.ToString(), ["Links"] = "[]", ["CoverPath"] = "" } });
        await live.Call("Save");
        Assert.Equal($"/workspace/{owner.Id}/posts", live.Effects.GetProperty("redirect").GetString());
        await app.AssertDatabaseHas("posts", new { title = "Tenant created", user_id = owner.Id });
        var table = await LiveDriver.Find(browser, $"/workspace/{owner.Id}/posts", "panel::resource-page");
        await table.Call("MountAction", "export"); await table.Call("ConfirmAction");
        Assert.DoesNotContain("Other tenant secret", Encoding.UTF8.GetString(Download(table)));
        await table.Call("MountAction", "import");
        var csv = await table.Upload("tenant.csv", Encoding.UTF8.GetBytes("Title,Body\nOther tenant secret,Current tenant copy\n"), "text/csv");
        await table.Set(new { ImportFile = csv }); await table.Call("PreviewImport"); await table.Call("ConfirmAction");
        await app.AssertDatabaseHas("posts", new { title = "Other tenant secret", body = "Current tenant copy", user_id = owner.Id });
        await app.AssertDatabaseHas("posts", new { id = secret.Id, body = "Body", user_id = other.Id });
        await app.Run(async () => { var user = await User.FindOrFail(owner.Id); user.EmailVerifiedAt = null; await user.Save(); });
        Assert.Equal(HttpStatusCode.Forbidden, (await table.Call("ApplySearch")).StatusCode);
    }

    [Fact]
    public async Task Has_many_manager_forces_parent_key_and_refuses_unrelated_records()
    {
        var browser = await app.SignUp("panel-relation@example.test");
        await app.SignUp("panel-relation-other@example.test");
        var owner = await UserFor("panel-relation@example.test");
        var other = await UserFor("panel-relation-other@example.test");
        var secret = await CreatePost(other.Id, "Unrelated post");
        var live = await LiveDriver.Find(browser, $"/workspace/{owner.Id}/users/{owner.Id}/edit", "panel::relation-manager");
        Assert.Equal(HttpStatusCode.Forbidden, (await live.Set(new { OwnerId = other.Id.ToString() })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await live.Call("EditRecord", secret.Id.ToString())).StatusCode);
        await live.Call("CreateRecord");
        await live.Set(new { Data = new Dictionary<string, string> { ["Title"] = "Related created", ["Body"] = "Related body", ["UserId"] = other.Id.ToString(), ["Links"] = "[]", ["CoverPath"] = "" } });
        Assert.Equal(HttpStatusCode.OK, (await live.Call("ConfirmAction")).StatusCode);
        await app.AssertDatabaseHas("posts", new { title = "Related created", user_id = owner.Id });
        Assert.Contains("Related created", live.Html);
    }

    [Fact]
    public async Task Many_to_many_manager_creates_attaches_and_detaches_without_deleting_the_record()
    {
        var browser = await app.SignUp("panel-pivot@example.test");
        await app.SignUp("panel-pivot-other@example.test");
        var owner = await UserFor("panel-pivot@example.test");
        var other = await UserFor("panel-pivot-other@example.test");
        var post = await CreatePost(owner.Id, "Tagged post");
        var tags = await app.Run(async () =>
        {
            var own = new Tag { UserId = owner.Id, Name = "Existing" }; await own.Save();
            var secret = new Tag { UserId = other.Id, Name = "Private tag" }; await secret.Save();
            return (own, secret);
        });
        var live = await LiveDriver.Find(browser, $"/admin/posts/{post.Id}/edit", "panel::relation-manager");
        await live.Call("CreateRecord");
        await live.Set(new Dictionary<string, object?> { ["Data.Name"] = "New tag" });
        Assert.Equal(HttpStatusCode.OK, (await live.Call("ConfirmAction")).StatusCode);
        Assert.Contains("New tag", live.Html);
        await live.Call("AttachRecord");
        Assert.DoesNotContain("Private tag", live.Html);
        await live.Set(new { AttachedId = tags.secret.Id.ToString() });
        Assert.Equal(HttpStatusCode.NotFound, (await live.Call("ConfirmAction")).StatusCode);
        await live.Set(new { AttachedId = tags.own.Id.ToString() });
        Assert.Equal(HttpStatusCode.OK, (await live.Call("ConfirmAction")).StatusCode);
        await app.AssertDatabaseHas("post_tag", new { post_id = post.Id, tag_id = tags.own.Id });
        await live.Call("DetachRecord", tags.own.Id.ToString());
        await live.Call("ConfirmAction");
        await app.AssertDatabaseMissing("post_tag", new { post_id = post.Id, tag_id = tags.own.Id });
        await app.AssertDatabaseHas("tags", new { id = tags.own.Id });
    }

    [Fact]
    public void Csv_parser_rejects_duplicate_headers_bad_quotes_and_row_limits()
    {
        foreach (var csv in new[] { "Title,Title\nx,y", "Title,Body\n\"unclosed,x", "Title,Body\nx,y\na,b" })
            Assert.Throws<FormatException>(() => TabularFile.ReadCsv(new MemoryStream(Encoding.UTF8.GetBytes(csv)), 1));
        var panel = DotBlaze.Panel.Panel.Make().Plugin(new SampleApp.Workspace.PublishingPlugin());
        Assert.Equal("publishing", panel.GetPlugin("publishing").GetId());
        Assert.Throws<InvalidOperationException>(() => panel.Plugin(new SampleApp.Workspace.PublishingPlugin()));
    }

    public sealed class LineItem
    {
        public string Name { get; set; } = "";
        public decimal Amount { get; set; }
        public bool Active { get; set; }
        public DateOnly? Date { get; set; }
    }
    [Fact]
    public void Repeater_converts_typed_items_and_rejects_invalid_values()
    {
        var field = Repeater.Make("Items").Schema(TextInput.Make("Name").Required(), TextInput.Make("Amount").Numeric(), Toggle.Make("Active"), DatePicker.Make("Date")).MinItems(1).MaxItems(2);
        const string json = "[{\"Name\":\"Item\",\"Amount\":\"12.50\",\"Active\":true,\"Date\":\"2026-12-02\",\"Forged\":\"ignored\"}]";
        var items = Assert.IsType<List<LineItem>>(field.ConvertValue(json, typeof(List<LineItem>)));
        Assert.Equal(12.50m, items[0].Amount); Assert.True(items[0].Active); Assert.Equal(new DateOnly(2026, 12, 2), items[0].Date);
        Assert.DoesNotContain("Forged", field.ReadValue(items));
        Assert.NotNull(field.Validate("[]", new Dictionary<string, string>()));
        Assert.Throws<FormatException>(() => field.ConvertValue(json.Replace("12.50", "invalid"), typeof(List<LineItem>)));
        Assert.NotNull(field.Validate("[{\"Name\":null}]", new Dictionary<string, string>()));
    }
}
