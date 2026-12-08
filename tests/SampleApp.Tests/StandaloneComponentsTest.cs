using System.Net;
using DotBlaze;
using SampleApp.Models;

namespace SampleApp.Tests;

[Collection("app")]
public class StandaloneComponentsTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Forms_actions_tables_schemas_infolists_and_widgets_work_on_an_ordinary_live_component()
    {
        using var browser = await app.SignUp("components@example.test");
        var html = await browser.GetStringAsync("/components");
        Assert.Contains("Standalone components", html);
        Assert.Contains("components@example.test", html);
        Assert.Contains("/_components/components.css", html);
        Assert.DoesNotContain("fi-sidebar", html);
        Assert.Contains("data-fi-chart", html);
        var live = await LiveDriver.Find(browser, "/components", "standalone-components");
        Assert.Equal(HttpStatusCode.OK, (await live.Call("Save")).StatusCode);
        Assert.Contains("required", live.Html, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.OK, (await live.Set(new Dictionary<string, object?> {
            ["Components.Forms.post.Title"] = "Standalone post", ["Components.Forms.post.Body"] = "A valid body",
            ["Components.Forms.note.Note"] = "Keep separate"
        }, ("Save", []))).StatusCode);
        Assert.Contains("Post created.", live.Html);
        Assert.Contains("Standalone post", live.Html);
        Assert.Equal("Keep separate", (string?)live.Data["Components"]?["forms"]?["note"]?["Note"]);
        Assert.Equal(HttpStatusCode.OK, (await live.Call("$components_mount", "clear-note")).StatusCode);
        Assert.Contains("<dialog", live.Html);
        Assert.Equal(HttpStatusCode.OK, (await live.Call("$components_confirm")).StatusCode);
        Assert.Equal("", (string?)live.Data["Components"]?["forms"]?["note"]?["Note"]);
        Assert.DoesNotContain("<dialog", live.Html);
        Assert.Equal(HttpStatusCode.OK, (await live.Set(new Dictionary<string, object?> { ["Components.Tables.posts.Search"] = "no matching title" })).StatusCode);
        Assert.Contains("No records found", live.Html);
    }

    [Fact]
    public async Task Uploads_reject_forged_paths_and_validate_content_before_storage()
    {
        using var browser = await app.SignUp("component-upload@example.test");
        var live = await LiveDriver.Find(browser, "/components", "standalone-components");
        Assert.Equal(HttpStatusCode.OK, (await live.Set(new Dictionary<string, object?> {
            ["Components.Forms.post.Title"] = "Upload post", ["Components.Forms.post.Body"] = "Valid body",
            ["Components.Forms.post.CoverPath"] = "someone-elses.png"
        }, ("Save", []))).StatusCode);
        Assert.Contains("stored paths cannot be supplied", live.Html);
        var fake = await live.Upload("image.png", "not an image"u8.ToArray(), "image/png");
        Assert.Equal(HttpStatusCode.OK, (await live.Set(new Dictionary<string, object?> {
            ["Components.Forms.post.CoverPath"] = "", ["Components.Uploads.post.CoverPath"] = fake
        }, ("Save", []))).StatusCode);
        Assert.Contains("Upload a PNG", live.Html);
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
        var upload = await live.Upload("valid.png", png, "image/png");
        await app.Run(async () =>
        {
            var disk = Storage.Fake("public");
            Assert.Equal(HttpStatusCode.OK, (await live.Set(new Dictionary<string, object?> { ["Components.Uploads.post.CoverPath"] = upload }, ("Save", []))).StatusCode);
            var post = await Post.Where(p => p.Title == "Upload post").FirstOrFail();
            Assert.NotNull(post.CoverPath); disk.AssertExists(post.CoverPath!);
        });
    }

    [Fact]
    public async Task Record_actions_recheck_scope_on_confirmation()
    {
        using var browser = await app.SignUp("component-revoke@example.test");
        var post = await app.Run(async () =>
        {
            var owner = await User.Where(u => u.Email == "component-revoke@example.test").FirstOrFail();
            var record = new Post { UserId = owner.Id, Title = "Original", Body = "Body" };
            await record.Save(); return record;
        });
        var live = await LiveDriver.Find(browser, "/components", "standalone-components");
        Assert.Equal(HttpStatusCode.OK, (await live.Call("$components_mount", "rename", "posts", post.Id.ToString())).StatusCode);
        await app.Run(async () =>
        {
            var other = await User.Factory().Create();
            var record = await Post.FindOrFail(post.Id); record.UserId = other.Id; await record.Save();
        });
        Assert.Equal(HttpStatusCode.Forbidden, (await live.Set(new Dictionary<string, object?> { ["Components.Forms.mounted-action.Title"] = "Forbidden" }, ("$components_confirm", []))).StatusCode);
        Assert.Equal("Original", await app.Run(async () => (await Post.FindOrFail(post.Id)).Title));
    }

    [Fact]
    public async Task Nested_items_lazy_instances_and_string_boolean_fields_are_isolated()
    {
        using var browser = await app.SignUp("component-items@example.test");
        var notes = (await LiveDriver.On(browser, "/components")).Where(c => (string?)c.Memo["name"] == "standalone-notes").ToArray();
        Assert.Equal(2, notes.Length);
        const string key = "Components_Forms_notes_Items";
        Assert.Equal(HttpStatusCode.OK, (await notes[0].Call("$components_items", key, "add", 0, 0)).StatusCode);
        Assert.Contains("Text", notes[0].Html);
        Assert.Equal(HttpStatusCode.OK, (await notes[0].Set(new Dictionary<string, object?> {
            ["Components.Items." + key + ".0.Text"] = "First item", ["Components.Forms.notes.Pinned"] = "true"
        }, ("Save", []))).StatusCode);
        Assert.Contains("Validated Personal notes", notes[0].Html);
        Assert.Equal(HttpStatusCode.OK, (await notes[1].Call("__lazyLoad")).StatusCode);
        Assert.DoesNotContain("First item", notes[1].Html);
        Assert.Equal(HttpStatusCode.Forbidden, (await notes[0].Set(new Dictionary<string, object?> { ["components.forms.notes.Hacked"] = "no" })).StatusCode);
    }

    [Fact]
    public async Task Advanced_filters_summaries_cards_wizard_and_modal_items_work()
    {
        using var browser = await app.SignUp("components-advanced@example.test");
        var ids = await app.Run(async () =>
        {
            var user = await User.Where(u => u.Email == "components-advanced@example.test").FirstOrFail();
            var first = new Post { UserId = user.Id, Title = "Example", Body = "First record" }; await first.Save();
            var second = new Post { UserId = user.Id, Title = "Draft", Body = "Second record" }; await second.Save();
            return new[] { first.Id, second.Id };
        });
        var live = await LiveDriver.Find(browser, "/components", "standalone-advanced");
        Assert.Equal(HttpStatusCode.OK, (await live.Call("$refresh")).StatusCode);
        Assert.Contains("fi-ta-group-header", live.Html);
        Assert.Contains("fi-ta-content-grid", live.Html);
        Assert.Contains("Count: 2", live.Html);
        Assert.Equal(HttpStatusCode.OK, (await live.Set(new Dictionary<string, object?> { ["Components.Tables.advanced.FilterLists.Title"] = new[] { "Example" } })).StatusCode);
        Assert.Equal("", (string?)live.Data["Components"]?["tables"]?["advanced"]?["appliedFilters"]?["Title"]);
        Assert.Equal(HttpStatusCode.OK, (await live.Call("$components_applyfilters", "advanced")).StatusCode);
        Assert.Contains("Count: 1", live.Html);
        Assert.Equal(HttpStatusCode.OK, (await live.Call("$components_resetfilters", "advanced")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await live.Call("$components_AddQueryRule", "advanced", "rules", 0, "Title")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await live.Set(new Dictionary<string, object?> { ["Components.Tables.advanced.QueryRules.rules.0.v"] = "Example" }, ("$components_applyfilters", ["advanced"]))).StatusCode);
        Assert.Contains("Count: 1", live.Html);
        Assert.Equal(HttpStatusCode.OK, (await live.Call("$components_cell", "advanced", ids[0].ToString(), "Title", "Updated example")).StatusCode);
        Assert.Equal("Updated example", await app.Run(async () => (await Post.FindOrFail(ids[0])).Title));
        Assert.Equal(HttpStatusCode.OK, (await live.Call("$components_wizard", "wizard", "wizard-compose", 0)).StatusCode);
        Assert.Contains("required", live.Html, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.OK, (await live.Set(new Dictionary<string, object?> { ["Components.Forms.wizard.Subject"] = "Hello" }, ("$components_wizard", ["wizard", "wizard-compose", 0]))).StatusCode);
        Assert.Contains("panel-wizard-step", live.Effects.ToString());
        Assert.Equal(HttpStatusCode.OK, (await live.Call("$components_mount", "attachment-note")).StatusCode);
        const string items = "Components_Forms_mounted-action_Checklist";
        Assert.Equal(HttpStatusCode.OK, (await live.Call("$components_items", items, "add", 0, 0)).StatusCode);
        var token = await live.Upload("note.txt", "attachment content"u8.ToArray(), "text/plain");
        await app.Run(async () =>
        {
            var disk = Storage.Fake("local");
            var response = await live.Set(new Dictionary<string, object?> {
                ["Components.Forms.mounted-action.Title"] = "Modal with files",
                ["Components.Items." + items + ".0.Task"] = "Finish",
                ["Components.Uploads.mounted-action.Attachment"] = token
            }, ("$components_confirm", []));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Single(await disk.Files("standalone-attachments"));
            Assert.Contains("Validated modal: Modal with files", live.Html);
            Assert.DoesNotContain("<dialog", live.Html);
        });
    }

    [Fact]
    public async Task Unknown_actions_state_and_out_of_scope_records_are_rejected()
    {
        using var browser = await app.SignUp("components-security@example.test");
        var live = await LiveDriver.Find(browser, "/components", "standalone-components");
        Assert.Equal(HttpStatusCode.Forbidden, (await live.Call("$components_mount", "missing")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await live.Call("$components_mount", "rename", "posts", "9999999")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await live.Set(new Dictionary<string, object?> { ["Components.Action"] = "clear-note" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await live.Set(new Dictionary<string, object?> { ["Components.Forms.post.UserId"] = "1" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await live.Call("DefineComponents")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await live.Set(new Dictionary<string, object?> { ["Components.Tables.posts.PerPage"] = "-1" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await live.Set(new Dictionary<string, object?> { ["Components.WidgetFilters.chart"] = "unknown" })).StatusCode);
    }
}
