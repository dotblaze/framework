using System.Net;
using System.Text.Json;
using DotBlaze;
using DotBlaze.Forms.Components;
using SampleApp.Models;

namespace SampleApp.Tests;

/// <summary>Form fields: rendering, validation rules, state conversion and saving through the Form showcase resource.</summary>
[Collection("app")]
public sealed class PanelFormsTest(BlogApp app) : IClassFixture<BlogApp>
{
    static readonly Dictionary<string, string> Empty = new();

    [Theory]
    [InlineData("89504E470D0A1A0A0000000D494844520000001000000009", "png")]
    [InlineData("47494638396110000900", "gif")]
    [InlineData("FFD8FFE000040000FFC0000B080009001001011100", "jpeg")]
    [InlineData("524946461600000057454250565038580A000000000000000F0000080000", "webp")]
    [InlineData("5249464616000000574542505650384C050000002F0F000200", "webp")]
    [InlineData("524946461600000057454250565038200A0000000000009D012A10000900", "webp")]
    public void Upload_rules_read_encoded_dimensions_and_reject_short_headers(string hex, string type)
    {
        var bytes = Convert.FromHexString(hex);
        using var stream = new MemoryStream(bytes);
        Microsoft.AspNetCore.Http.FormFile FileOf(int length) => new(stream, 0, length, "Photo", "any.bin")
            { Headers = new Microsoft.AspNetCore.Http.HeaderDictionary(), ContentType = "image/" + type };
        var upload = FileUpload.Make("Photo").ImageDimensions(16, 9, 16, 9).ImageAspectRatio("16:9");
        Assert.Null(upload.ValidateFile(FileOf(bytes.Length)));
        Assert.NotNull(upload.ValidateFile(FileOf(bytes.Length - 1 - (type == "jpeg" ? 3 : 0))));
        Assert.NotNull(upload.ImageAspectRatio("1:1").ValidateFile(FileOf(bytes.Length)));
        Assert.NotNull(upload.ImageAspectRatio("16:9").ImageDimensions(maxWidth: 15).ValidateFile(FileOf(bytes.Length)));
        Assert.Throws<ArgumentException>(() => upload.ImageDimensions(minWidth: 12, maxWidth: 4));
    }

    [Fact]
    public Task Upload_prefix_keeps_generated_names_unique_and_rejects_paths() => app.Run(async () =>
    {
        var disk = Storage.Fake();
        using var bytes = new MemoryStream([1, 2, 3]);
        var file = new Microsoft.AspNetCore.Http.FormFile(bytes, 0, bytes.Length, "Document", "invoice.exe");
        var upload = FileUpload.Make("Document").FileNamePrefixUsing(name => Path.GetFileNameWithoutExtension(name));
        var first = await upload.Store(file);
        var second = await upload.Store(file);
        Assert.Matches(@"^panel/invoice-[0-9a-f]{32}\.bin$", first);
        Assert.NotEqual(first, second);
        disk.AssertExists(first);
        disk.AssertExists(second);
        await Assert.ThrowsAsync<ArgumentException>(() => upload.FileNamePrefixUsing(_ => "../escape").Store(file));
    });

    [Fact]
    public void Locked_uploads_allow_appending_but_prevent_loss_of_stored_paths()
    {
        var field = FileUpload.Make("Photo").Deletable(false);
        Assert.NotNull(field.ValidateRetention(["a"], [], 0));
        Assert.NotNull(field.ValidateRetention(["a"], ["a"], 1));
        Assert.Null(field.Multiple().ValidateRetention(["a"], ["a"], 1));
        Assert.NotNull(field.Validate("null", Empty));
    }
    static string? Check(Field field, string value, Dictionary<string, string>? state = null) => field.Validate(value, state ?? Empty);

    [Fact]
    public void Code_editor_supports_builtin_languages_custom_modules_and_wrapping()
    {
        var field = CodeEditor.Make("Snippet");
        Assert.Null(field.ResolveLanguage(Empty));
        Assert.False(field.IsWrapped);
        foreach (var language in Enum.GetValues<CodeEditorLanguage>())
            Assert.Equal(language.ToString().ToLowerInvariant(), field.Language(language).ResolveLanguage(Empty));
        Assert.Equal("json", field.Language("JSON").LanguageName);
        Assert.Equal("cpp", field.Language("C++").LanguageName);
        Assert.Equal("/js/custom.js", field.Language("/js/custom.js").LanguageName);
        Assert.Throws<ArgumentException>(() => field.Language("javascript:alert(1)"));
        Assert.Throws<ArgumentException>(() => field.Language("unsupported"));
        field.Language(values => values.GetValueOrDefault("Language", "json"));
        Assert.Equal("python", field.ResolveLanguage(new Dictionary<string, string> { ["Language"] = "Python" }));
        Assert.True(field.Wrap().IsWrapped);
        Assert.False(field.Wrap(false).IsWrapped);
        Assert.Equal("Loading...", field.LoadingPlaceholder("Loading...").LoadingPlaceholderText);
        Assert.Equal("Loading code editor...", field.LoadingPlaceholder(null).LoadingPlaceholderText);
    }

    [Fact]
    public void File_upload_options_and_limits_are_validated_on_the_server()
    {
        var field = FileUpload.Make("Photos").Multiple().MinFiles(2).MaxFiles(3).MinSize(1).MaxSize(2)
            .Image().ImageEditor().ImageEditorAspectRatioOptions(null, "16:9", "1:1").ImageEditorMode(2)
            .ImageEditorViewportWidth("800").ImageEditorViewportHeight("600").Openable().Previewable(false).Pasteable(false);
        Assert.NotNull(field.ValidateCount(1));
        Assert.Null(field.ValidateCount(2));
        Assert.NotNull(field.ValidateCount(4));
        using var bytes = new MemoryStream(new byte[512]);
        var file = new Microsoft.AspNetCore.Http.FormFile(bytes, 0, bytes.Length, "Photos", "photo.png") { Headers = new Microsoft.AspNetCore.Http.HeaderDictionary(), ContentType = "image/png" };
        Assert.Equal("File must be at least 1 KB.", field.ValidateFile(file));
        Assert.Throws<ArgumentException>(() => field.ImageEditorAspectRatioOptions("0:1"));
        Assert.Throws<ArgumentException>(() => field.ImageEditorViewportWidth("20000"));
        Assert.Throws<ArgumentOutOfRangeException>(() => field.MaxParallelUploads(0));
        Assert.Null(FileUpload.SafeUrl("javascript:alert(1)"));
        Assert.Null(FileUpload.SafeUrl("//outside.test/image.png"));
        Assert.Equal("/storage/photo.png", FileUpload.SafeUrl("/storage/photo.png"));
        using var options = JsonDocument.Parse(JsonSerializer.Serialize(field.ClientOptions()));
        Assert.True(options.RootElement.GetProperty("editor").GetBoolean());
        Assert.False(options.RootElement.GetProperty("allowImagePreview").GetBoolean());
        Assert.Equal(2, options.RootElement.GetProperty("editorMode").GetInt32());
        Assert.Equal("250", field.ImagePreviewHeight("250").ImagePreviewHeightValue);
    }

    [Fact]
    public void Common_rules_validate_like_laravel_and_use_custom_messages()
    {
        Assert.Equal("Name is required.", Check(TextInput.Make("Name").Required(), " "));
        Assert.Null(Check(TextInput.Make("Name"), ""));
        Assert.Equal("Enter a valid email address.", Check(TextInput.Make("Email").Email(), "nope"));
        Assert.Equal("Enter a valid URL.", Check(TextInput.Make("Site").Url(), "javascript:alert(1)"));
        Assert.Null(Check(TextInput.Make("Site").Url(), "https://example.test/a"));
        Assert.NotNull(Check(TextInput.Make("Code").Regex("^[A-Z]+$"), "abc"));
        Assert.Equal("Name must be at least 3 characters.", Check(TextInput.Make("Name").MinLength(3), "ab"));
        Assert.Equal("Name must be at most 2 characters.", Check(TextInput.Make("Name").MaxLength(2), "abc"));
        Assert.Equal("Age must be at least 18.", Check(TextInput.Make("Age").Numeric().MinValue(18), "17"));
        Assert.Equal("Age must be an integer.", Check(TextInput.Make("Age").Integer(), "1.5"));
        Assert.NotNull(Check(TextInput.Make("Size").In("s", "m"), "xl"));
        Assert.NotNull(Check(TextInput.Make("Size").NotIn("xl"), "xl"));
        Assert.NotNull(Check(TextInput.Make("Phone").Tel(), "call me"));
        var state = new Dictionary<string, string> { ["Password"] = "secret", ["PasswordConfirmation"] = "other", ["Kind"] = "company", ["Start"] = "2026-05-01" };
        Assert.Equal("Password confirmation does not match.", Check(TextInput.Make("Password").Confirmed(), "secret", state));
        Assert.NotNull(Check(TextInput.Make("Repeat").Same("Password"), "x", state));
        Assert.NotNull(Check(TextInput.Make("Other").Different("Password"), "secret", state));
        Assert.Equal("Vat is required.", Check(TextInput.Make("Vat").RequiredIf("Kind", "company"), "", state));
        Assert.Null(Check(TextInput.Make("Vat").RequiredIf("Kind", "person"), "", state));
        Assert.NotNull(Check(TextInput.Make("Unit").RequiredWith("Start"), "", state));
        Assert.Equal("End must be a date after Start.", Check(DatePicker.Make("End").After("Start"), "2026-04-01", state));
        Assert.Null(Check(DatePicker.Make("End").After("Start"), "2026-06-01", state));
        Assert.NotNull(Check(DatePicker.Make("Due").Before("2000-01-01"), "2026-01-01"));
        Assert.Equal("No admins.", Check(TextInput.Make("User").Rule((v, _) => v == "admin" ? "No admins." : null), "admin"));
        var custom = TextInput.Make("Email").Required().ValidationAttribute("work email").ValidationMessages(new Dictionary<string, string> { ["required"] = "We need your :attribute." });
        Assert.Equal("We need your work email.", Check(custom, ""));
        Assert.Equal("Terms must be accepted.", Check(Checkbox.Make("Terms").Required(), "false"));
    }

    [Fact]
    public void Option_fields_validate_and_convert_lists()
    {
        var select = Select.Make("Tech").Multiple().Options(new Dictionary<string, string> { ["a"] = "A", ["b"] = "B", ["c"] = "C" }).MaxItems(2);
        Assert.Null(Check(select, "[\"a\",\"b\"]"));
        Assert.Equal("Choose an available option.", Check(select, "[\"z\"]"));
        Assert.Equal("Choose at most 2 options.", Check(select, "[\"a\",\"b\",\"c\"]"));
        Assert.Equal("Tech is required.", Check(Select.Make("Tech").Multiple().Required().Options(new Dictionary<string, string> { ["a"] = "A" }), "[]"));
        Assert.Equal(["a", "b"], (List<string>)select.ConvertValue("[\"a\",\"b\"]", typeof(List<string>))!);
        Assert.Equal("[\"a\"]", select.ConvertValue("[\"a\"]", typeof(string)));
        Assert.Equal("[\"x\",\"y\"]", select.ReadValue(new[] { "x", "y" }));
        var dependent = Select.Make("City").Options(state => state.GetValueOrDefault("Country") == "nl" ? new Dictionary<string, string> { ["ams"] = "Amsterdam" } : new Dictionary<string, string>());
        Assert.Null(Check(dependent, "ams", new() { ["Country"] = "nl" }));
        Assert.NotNull(Check(dependent, "ams", new() { ["Country"] = "id" }));
        Assert.Null(Check(Radio.Make("Ok").Boolean(), "true"));
        Assert.Equal(true, Radio.Make("Ok").Boolean().ConvertValue("true", typeof(bool)));
        Assert.NotNull(Check(CheckboxList.Make("F").Options(new Dictionary<string, string> { ["x"] = "X" }), "not json"));
        Assert.Equal(new[] { 1, 3 }, (int[])CheckboxList.Make("F").ConvertValue("[\"1\",\"3\"]", typeof(int[]))!);
        Assert.Null(Check(ToggleButtons.Make("S").Multiple().Options(new Dictionary<string, string> { ["x"] = "X", ["y"] = "Y" }), "[\"y\"]"));
    }

    [Fact]
    public void Collection_date_color_slider_and_editor_fields_convert_state()
    {
        var tags = TagsInput.Make("Tags");
        Assert.Equal("[\"a\",\"b\"]", tags.ReadValue(new List<string> { "a", "b" }));
        Assert.Equal("Each tag can only be added once.", Check(tags, "[\"a\",\"A\"]"));
        var csv = TagsInput.Make("Keywords").Separator(",");
        Assert.Equal("a,b", csv.ConvertValue("a, b", typeof(string)));
        Assert.Equal(["a", "b"], (List<string>)csv.ConvertValue("a,b", typeof(List<string>))!);
        var meta = KeyValue.Make("Meta");
        Assert.Equal("{\"color\":\"red\"}", meta.ReadValue(new Dictionary<string, string> { ["color"] = "red" }));
        Assert.Equal("red", ((Dictionary<string, string>)meta.ConvertValue("{\"color\":\"red\"}", typeof(Dictionary<string, string>))!)["color"]);
        Assert.NotNull(Check(meta, "{\"\":\"x\"}"));
        var date = DatePicker.Make("Day").MinDate("2026-01-01");
        Assert.Equal("2026-03-04", date.ReadValue(new DateTime(2026, 3, 4, 10, 0, 0)));
        Assert.Equal(new DateOnly(2026, 3, 4), date.ConvertValue("2026-03-04", typeof(DateOnly?)));
        Assert.Null(date.ConvertValue("", typeof(DateOnly?)));
        Assert.NotNull(Check(date, "2025-12-31"));
        Assert.NotNull(Check(date, "04/03/2026"));
        var at = DateTimePicker.Make("At").Seconds(false);
        Assert.Equal("2026-03-04T10:30", at.ReadValue(new DateTime(2026, 3, 4, 10, 30, 15)));
        Assert.Equal(new DateTime(2026, 3, 4, 10, 30, 0), at.ConvertValue("2026-03-04T10:30", typeof(DateTime)));
        var time = TimePicker.Make("Opens").Seconds(false);
        Assert.Equal("09:15", time.ConvertValue("09:15", typeof(string)));
        Assert.Equal(new TimeOnly(9, 15), time.ConvertValue("09:15", typeof(TimeOnly)));
        Assert.Null(Check(ColorPicker.Make("C"), "#ff0000"));
        Assert.NotNull(Check(ColorPicker.Make("C").Rgb(), "#ff0000"));
        Assert.Null(Check(ColorPicker.Make("C").Hsl(), "hsl(210, 50%, 40%)"));
        var range = Slider.Make("Price").Range(0, 100).Dual();
        Assert.Equal("[\"0\",\"100\"]", range.DefaultValue);
        Assert.Equal("Choose a valid range.", Check(range, "[\"80\",\"20\"]"));
        Assert.NotNull(Check(Slider.Make("Rating").Range(0, 10), "11"));
        Assert.Equal("<p>Hi <strong>there</strong> <a href=\"https://x.test\" rel=\"noopener noreferrer nofollow\">link</a></p>alert(1)",
            HtmlSanitizer.Sanitize("<p onclick=\"x()\">Hi <strong>there</strong> <a href=\"https://x.test\" target=\"_top\">link</a></p><script>bad()</script><img src=x onerror=alert(1)>alert(1)"));
        Assert.Equal("<a>x</a>", HtmlSanitizer.Sanitize("<a href=\"java\tscript:alert(1)\">x</a>"));
        Assert.Equal("<p>x</p>", RichEditor.Make("Body").ConvertValue("<p>x</p><style>p{}</style>", typeof(string)));
        Assert.Equal("Body is required.", Check(RichEditor.Make("Body").Required(), "<p><br></p>"));
    }

    [Fact]
    public void Builder_stores_type_and_data_and_validates_each_block()
    {
        var builder = Builder.Make("Content").Blocks(
            Block.Make("heading").Schema(TextInput.Make("Text").Required(), TextInput.Make("Level").Numeric()),
            Block.Make("quote").Schema(Textarea.Make("Body")).MaxItems(1));
        var rows = builder.ReadRows("[{\"type\":\"heading\",\"data\":{\"Text\":\"Hello\",\"Level\":2,\"Extra\":\"x\"}}]");
        Assert.Equal("heading", rows[0][Builder.TypeKey]);
        Assert.Equal("2", rows[0]["Level"]);
        var json = builder.WriteRows(rows);
        Assert.Null(builder.Validate(json, Empty));
        using var saved = JsonDocument.Parse((string)builder.ConvertValue(json, typeof(string))!);
        Assert.Equal("heading", saved.RootElement[0].GetProperty("type").GetString());
        Assert.Equal(2m, saved.RootElement[0].GetProperty("data").GetProperty("Level").GetDecimal());
        Assert.False(saved.RootElement[0].GetProperty("data").TryGetProperty("Extra", out _));
        Assert.Equal("Item 1: Text is required.", builder.Validate("[{\"type\":\"heading\",\"data\":{}}]", Empty));
        Assert.Equal("Item 1: choose an available block.", builder.Validate("[{\"type\":\"script\",\"data\":{}}]", Empty));
        Assert.Equal("Add at most 1 Quote blocks.", builder.Validate("[{\"type\":\"quote\",\"data\":{}},{\"type\":\"quote\",\"data\":{}}]", Empty));
        Assert.Equal("Heading 1", builder.ItemLabel(rows[0], 0));
        Assert.Equal("Add to content", builder.AddActionLabelText);
    }

    [Fact]
    public async Task Showcase_renders_every_field_kind()
    {
        var browser = await app.SignUp("forms-render@example.test");
        var html = await browser.GetStringAsync("/admin/form-showcase/create");
        foreach (var marker in new[] { "data-fi-field=\"tags\"", "data-fi-field=\"key-value\"", "data-fi-field=\"rich-editor\"", "data-fi-field=\"markdown\"",
            "data-fi-field=\"code\"", "data-fi-field=\"color\"", "data-fi-field=\"slider\"", "data-fi-field=\"date\"", "data-fi-field=\"checkbox-list\"",
            "data-fi-field=\"select\"", "data-fi-field=\"file-upload\"", "fi-fo-toggle-buttons", "role=\"switch\"", "type=\"radio\"", "fi-input-wrp-prefix",
            "fi-fo-field-label-hint", "data-fi-mask=\"(999) 999-9999\"", "data-fi-reveal", "type=\"date\"", "type=\"time\"",
            "star-rating", "Add link", "Add to blocks", "fi-fo-field-label-required-mark", "id=\"Data-Source\"" })
            Assert.True(html.Contains(marker), marker);
        Assert.Contains("/assets/panel.bundle.js", html);
        var js = await browser.GetStringAsync("/admin/assets/panel.bundle.js");
        Assert.Contains("DotBlazeForms", js);
        Assert.Contains(".fi-input-wrp", await browser.GetStringAsync("/admin/assets/panel.css"));
    }

    [Fact]
    public async Task Showcase_saves_converted_values_and_reads_them_back()
    {
        var browser = await app.SignUp("forms-save@example.test");
        var live = await LiveDriver.Find(browser, "/admin/form-showcase/create", "panel::resource-page");
        await live.Call("ModifyRepeater", "Blocks", "add", 0, 0, "heading");
        await live.Call("ModifyRepeater", "Links", "add");
        await live.Set(new Dictionary<string, object?>
        {
            ["Data.Name"] = "Showcase one", ["Data.Category"] = "software", ["Data.Technologies"] = "[\"dotnet\",\"vue\"]", ["Data.IsActive"] = true,
            ["Data.Features"] = "[\"api\",\"sso\"]", ["Data.Status"] = "review", ["Data.Channels"] = "[\"web\"]", ["Data.ReleaseDate"] = "2026-05-01",
            ["Data.PublishAt"] = "2026-05-02T09:30", ["Data.OpensAt"] = "08:00", ["Data.Price"] = "19.99", ["Data.Quantity"] = "3",
            ["Data.Content"] = "<p>Hello <script>x</script><strong>world</strong></p>", ["Data.Tags"] = "[\"alpha\",\"beta\"]", ["Data.Keywords"] = "one,two",
            ["Data.Meta"] = "{\"color\":\"blue\"}", ["Data.Color"] = "#336699", ["Data.Accent"] = "rgb(1, 2, 3)", ["Data.Rating"] = "7", ["Data.PriceRange"] = "[\"100\",\"500\"]",
            ["Data.Stars"] = "4", ["Data.Password"] = "longpassword", ["Data.PasswordConfirmation"] = "longpassword",
            ["RepeaterData.Blocks.0.Content"] = "Intro", ["RepeaterData.Links.0.Label"] = "Docs", ["RepeaterData.Links.0.Url"] = "https://example.test", ["RepeaterData.Links.0.External"] = "true",
        });
        var saveResponse = await live.Call("Save"); Assert.True(saveResponse.StatusCode == HttpStatusCode.OK, await saveResponse.Content.ReadAsStringAsync());
        Assert.True(live.Effects.TryGetProperty("redirect", out _), live.Html);
        var record = await app.Run(() => FormShowcase.Where(r => r.Name == "Showcase one").FirstOrFail());
        Assert.Equal("[\"dotnet\",\"vue\"]", record.Technologies);
        Assert.True(record.IsActive);
        Assert.Equal(new DateTime(2026, 5, 1), record.ReleaseDate);
        Assert.Equal(new DateTime(2026, 5, 2, 9, 30, 0), record.PublishAt);
        Assert.Equal("08:00", record.OpensAt);
        Assert.Equal(19.99m, record.Price);
        Assert.Equal("<p>Hello <strong>world</strong></p>", record.Content);
        Assert.Equal("one,two", record.Keywords);
        Assert.Equal("{\"color\":\"blue\"}", record.Meta);
        Assert.Equal(4, record.Stars);
        Assert.Equal("REF-0001", record.Reference);
        using (var blocks = JsonDocument.Parse(record.Blocks))
        {
            Assert.Equal("heading", blocks.RootElement[0].GetProperty("type").GetString());
            Assert.Equal("Intro", blocks.RootElement[0].GetProperty("data").GetProperty("Content").GetString());
        }
        using (var links = JsonDocument.Parse(record.Links)) Assert.True(links.RootElement[0].GetProperty("External").GetBoolean());

        var edit = await LiveDriver.Find(browser, $"/admin/form-showcase/{record.Id}/edit", "panel::resource-page");
        var page = await browser.GetStringAsync($"/admin/form-showcase/{record.Id}/edit");
        Assert.Contains("value=\"Showcase one\"", page);
        Assert.Contains("Intro 1", page);
        Assert.Contains("data-tag=\"alpha\"", page);
        Assert.Contains("value=\"2026-05-01\"", page);
        await edit.Call("ModifyRepeater", "Blocks", "clone", 0);
        await edit.Call("Save");
        var saved = await app.Run(() => FormShowcase.FindOrFail(record.Id));
        Assert.Equal(2, JsonDocument.Parse(saved.Blocks).RootElement.GetArrayLength());
    }

    [Fact]
    public async Task Server_validation_runs_rules_unique_and_dehydrated_fields()
    {
        var browser = await app.SignUp("forms-validate@example.test");
        var owner = await app.Run(() => User.Where(u => u.Email == "forms-validate@example.test").FirstOrFail());
        var existing = await app.Run(async () => { var r = new FormShowcase { UserId = owner.Id, Name = "Taken name" }; await r.Save(); return r; });
        var live = await LiveDriver.Find(browser, "/admin/form-showcase/create", "panel::resource-page");
        await live.Set(new Dictionary<string, object?>
        {
            ["Data.Name"] = "Taken name", ["Data.Category"] = "service", ["Data.Sku"] = "bad", ["Data.Email"] = "nope", ["Data.Price"] = "5",
            ["Data.Password"] = "longpassword", ["Data.PasswordConfirmation"] = "different", ["Data.Technologies"] = "[\"dotnet\",\"vue\",\"react\",\"laravel\"]",
            ["Data.Tags"] = "{bad", ["Data.ReleaseDate"] = "2026-05-01", ["Data.PublishAt"] = "2026-04-01T10:00",
        });
        await live.Call("Save");
        foreach (var message in new[] { "The Name has already been taken.", "Country is required.", "Use the ABC-123 format for SKU.", "Enter a valid email address.",
            "Quantity is required when Price is present.", "Password confirmation does not match.", "Choose at most 3 options.", "Enter a valid list of tags.",
            "Publish At must be a date after ReleaseDate." })
            Assert.Contains(System.Net.WebUtility.HtmlEncode(message), live.Html);
        Assert.Contains("fi-fo-field-error", live.Html);
        await app.AssertDatabaseMissing("form_showcases", new { name = "Taken name", category = "service" });

        // ignoreRecord: saving the record under its own name passes the unique rule.
        var edit = await LiveDriver.Find(browser, $"/admin/form-showcase/{existing.Id}/edit", "panel::resource-page");
        Assert.Equal(HttpStatusCode.OK, (await edit.Call("Save")).StatusCode);
        Assert.True(edit.Effects.TryGetProperty("redirect", out _), edit.Html);
    }

    [Fact]
    public async Task Action_modal_fields_validate_and_unknown_blocks_are_refused()
    {
        var browser = await app.SignUp("forms-action@example.test");
        var owner = await app.Run(() => User.Where(u => u.Email == "forms-action@example.test").FirstOrFail());
        var record = await app.Run(async () => { var r = new FormShowcase { UserId = owner.Id, Name = "Action target" }; await r.Save(); return r; });
        var live = await LiveDriver.Find(browser, "/admin/form-showcase", "panel::resource-page");
        var mounted = await live.Call("MountAction", "schedule", record.Id.ToString());
        Assert.True(mounted.IsSuccessStatusCode, await mounted.Content.ReadAsStringAsync());
        Assert.Contains("role=\"switch\"", live.Html);
        Assert.Contains("data-fi-field=\"tags\"", live.Html);
        await live.Set(new Dictionary<string, object?> { ["ActionData.Date"] = "2000-01-01", ["ActionData.Channel"] = "email" });
        await live.Call("ConfirmAction");
        Assert.Contains("Date must be a date after or equal to today.", live.Html);
        await live.Set(new Dictionary<string, object?> { ["ActionData.Date"] = DateTime.Today.AddDays(2).ToString("yyyy-MM-dd") });
        await live.Call("ConfirmAction");
        Assert.DoesNotContain("Date must be a date after or equal to today.", live.Html);
        var saved = await app.Run(() => FormShowcase.FindOrFail(record.Id));
        Assert.Equal("[\"email\"]", saved.Channels);

        var create = await LiveDriver.Find(browser, "/admin/form-showcase/create", "panel::resource-page");
        Assert.NotEqual(HttpStatusCode.OK, (await create.Call("ModifyRepeater", "Blocks", "add", 0, 0, "script")).StatusCode);
    }
}
