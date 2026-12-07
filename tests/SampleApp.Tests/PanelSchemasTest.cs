using System.Net;
using DotBlaze;
using DotBlaze.Infolists.Components;
using DotBlaze.Panel;
using DotBlaze.Schemas;
using DotBlaze.Schemas.Components;
using SampleApp.Models;

namespace SampleApp.Tests;
using Schema = DotBlaze.Schemas.Schema;

[Collection("app")]
public sealed class PanelSchemasTest(BlogApp app) : IClassFixture<BlogApp>
{
    Task<User> UserFor(string email) => app.Run(() => User.Where(u => u.Email == email).FirstOrFail());
    Task<SchemaDemo> CreateDemo(long owner, string name) => app.Run(async () =>
    {
        var demo = new SchemaDemo
        {
            UserId = owner, Name = name, Email = "demo@example.test", Status = "published", IsFeatured = true, Price = 1234.5m,
            Color = "#10b981", Tags = "alpha, beta", Bio = "**Bold** <script>alert(1)</script>", Settings = "{\"theme\":\"dark\"}",
            Payload = "{\"id\":1}", Milestones = "[{\"Title\":\"Kickoff\",\"Date\":\"2026-01-05\",\"Done\":true}]", Website = "javascript:alert(1)"
        };
        await demo.Save();
        return demo;
    });

    [Fact]
    public void Layouts_take_responsive_columns_and_span_the_full_row()
    {
        var grid = Grid.Make(new { @default = 1, md = 2, xl = 3 });
        Assert.Equal(new GridColumns(1, Md: 2, Xl: 3), grid.GridColumns);
        Assert.Equal(3, grid.ColumnCount);
        Assert.True(grid.GridColumns.IsResponsive);
        Assert.Equal(0, grid.ColumnSpanValue);
        Assert.Equal(new GridColumns(2, Lg: 4), GridColumns.From(new Dictionary<string, int> { ["default"] = 2, ["lg"] = 4 }));
        Assert.Throws<ArgumentException>(() => Grid.Make(new { huge = 2 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Grid.Make(13));
        Assert.Equal(0, Section.Make("A").ColumnSpanValue);
        Assert.Equal(0, Section.Make("A").ColumnSpan(2).ColumnSpanFull().ColumnSpanValue);
        Assert.Contains("fi-sc-no-grow", Text.Make("x").Grow(false).ExtraClasses);
        Assert.Null(Text.Make("x").Grow(false).Grow().ExtraClasses);
        Assert.Throws<ArgumentException>(() => Text.Make("x").Color("red;}"));
        Assert.Throws<ArgumentException>(() => Text.Make("x").Size("huge"));
    }

    [Fact]
    public void Tabs_and_wizard_steps_are_part_of_the_schema_but_repeatable_items_are_not()
    {
        var schema = Schema.Make().Components(
            Tabs.Make("Settings", Tab.Make("General").Schema(DotBlaze.Forms.Components.TextInput.Make("Name")), Tab.Make("Advanced").Badge(3)),
            Wizard.Make(Step.Make("One").Schema(DotBlaze.Forms.Components.TextInput.Make("Email"))).Key("signup"),
            RepeatableEntry.Make("Items").Schema(TextEntry.Make("Title")));
        var names = schema.Flatten().Select(c => c.Name).Where(n => n.Length > 0).ToArray();
        Assert.Equal(["Name", "Email", "Items"], names);
        var tabs = (Tabs)schema.Items[0];
        Assert.Equal("tabs-settings", tabs.Identifier("tabs"));
        Assert.Equal("advanced", tabs.TabList[1].Slug);
        Assert.Equal("3", tabs.TabList[1].BadgeText);
        Assert.Equal("wizard-signup", ((Wizard)schema.Items[1]).WizardId);
        Assert.Throws<ArgumentException>(() => Tabs.Make().PersistTabInQueryString("a b"));
    }

    [Fact]
    public void Text_entry_formats_like_filament()
    {
        var record = new SchemaDemo { Price = 1234.5m, Name = "A fairly long product name", Tags = "a, b ,c", CreatedAt = new DateTime(2026, 1, 5, 10, 0, 0) };
        Assert.Equal("$1,234.50", TextEntry.Make("Price").Money("usd").Display(record));
        Assert.Equal("€12.35", TextEntry.Make("Price").Money("eur", divideBy: 100).Display(record));
        Assert.Equal("1,234.500", TextEntry.Make("Price").Numeric(3).Display(record));
        Assert.Equal("A fairly...", TextEntry.Make("Name").Limit(8).Display(record));
        Assert.Equal("A fairly long...", TextEntry.Make("Name").Words(3).Display(record));
        Assert.Equal("#A fairly long product name!", TextEntry.Make("Name").Prefix("#").Suffix("!").Display(record));
        Assert.Equal(["a", "b", "c"], TextEntry.Make("Tags").Separator(",").FormattedItems(record));
        Assert.Equal("Jan 5, 2026", TextEntry.Make("CreatedAt").Date().Display(record));
        Assert.Equal("2026-01-05 10:00", TextEntry.Make("CreatedAt").DateTime("yyyy-MM-dd HH:mm").Display(record));
        Assert.Equal("3 days ago", TextEntry.Relative(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 1, 5, 1, 0, 0, DateTimeKind.Utc)));
        Assert.Equal("in 2 hours", TextEntry.Relative(new DateTime(2026, 1, 5, 3, 0, 0, DateTimeKind.Utc), new DateTime(2026, 1, 5, 1, 0, 0, DateTimeKind.Utc)));
        var status = TextEntry.Make("Status").Badge().Color(state => state is "published" ? "success" : "gray");
        Assert.Equal("success", status.ResolveColor("published"));
        Assert.Equal("gray", status.ResolveColor("draft"));
        Assert.Equal("fallback", TextEntry.Make("Website").Default("fallback").Display(new SchemaDemo()));
        Assert.Equal("computed", TextEntry.Make("x").State(_ => "computed").Display(record));
        Assert.Equal(["x", "y"], TextEntry.Make("List").State(_ => new[] { "x", "y" }).FormattedItems(record));
    }

    [Fact]
    public void Other_entries_read_their_state_safely()
    {
        var icon = IconEntry.Make("IsFeatured").Boolean();
        Assert.Equal(("heroicon-o-check-circle", "success"), icon.Resolve(true));
        Assert.Equal(("heroicon-o-x-circle", "danger"), icon.Resolve("false"));
        Assert.Equal(("heroicon-o-pencil", "warning"), IconEntry.Make("Status").Icon(s => s is "draft" ? "heroicon-o-pencil" : null).Color("warning").Resolve("draft"));
        Assert.Equal("#10b981", ColorEntry.SafeColor("#10b981"));
        Assert.Equal("rgb(0 0 0 / 0.5)", ColorEntry.SafeColor("rgb(0 0 0 / 0.5)"));
        Assert.Null(ColorEntry.SafeColor("red;background:url(x)"));
        Assert.Equal([new("theme", "dark"), new("n", "2")], KeyValueEntry.Make("Settings").Pairs("{\"theme\":\"dark\",\"n\":2}"));
        Assert.Equal([new("a", "1")], KeyValueEntry.Make("Settings").Pairs(new Dictionary<string, int> { ["a"] = 1 }));
        Assert.Empty(KeyValueEntry.Make("Settings").Pairs("not json"));
        Assert.Contains("\n  \"id\": 1", CodeEntry.Make("Payload").Language("json").Code("{\"id\":1}"));
        var items = RepeatableEntry.Make("Milestones").ItemsOf("[{\"Title\":\"Kickoff\",\"Done\":true}, 3]");
        Assert.Single(items);
        Assert.Equal("Kickoff", TextEntry.Make("Title").Display(items[0]));
        Assert.Equal(["a.png", "b.png"], ImageEntry.Make("Images").Paths("[\"a.png\",\"b.png\"]"));
        Assert.True(ImageEntry.IsUrl("https://example.test/a.png"));
        Assert.False(ImageEntry.IsUrl("covers/a.png"));
    }

    [Fact]
    public void Html_is_sanitized_and_urls_are_checked()
    {
        var html = SchemaViews.SanitizeHtml("<p onclick=\"x()\">Hi <strong>there</strong><script>alert(1)</script><a href=\"javascript:alert(1)\">bad</a><a href=\"https://example.test\">ok</a><img src=x onerror=alert(1)><iframe src=\"https://evil\"></iframe><custom>kept text</custom></p>");
        Assert.DoesNotContain("script", html);
        Assert.DoesNotContain("onclick", html);
        Assert.DoesNotContain("onerror", html);
        Assert.DoesNotContain("javascript:", html);
        Assert.DoesNotContain("iframe", html);
        Assert.Contains("<strong>there</strong>", html);
        Assert.Contains("href=\"https://example.test\"", html);
        Assert.Contains("kept text", html);
        Assert.Null(SchemaViews.SafeUrl("javascript:alert(1)"));
        Assert.Null(SchemaViews.SafeUrl(" JaVa\tscript:alert(1)"));
        Assert.Equal("/relative", SchemaViews.SafeUrl("/relative"));
        Assert.Equal("mailto:a@example.test", SchemaViews.SafeUrl("mailto:a@example.test"));
    }

    [Fact]
    public async Task Form_renders_layouts_and_prime_components()
    {
        var browser = await app.SignUp("schemas-form@example.test");
        var form = await browser.GetStringAsync("/admin/schema-demos/create?tab=details");
        Assert.Contains("class=\"fi-callout fi-color fi-color-info\"", form);
        Assert.Contains("role=\"tablist\" aria-label=\"Options\"", form);
        Assert.Contains("panel-section fi-section fi-sc-section", form);
        Assert.Contains("fi-grid-responsive fi-grid-md", form);
        Assert.Contains("fi-sc-flex fi-from-md fi-align-center", form);
        Assert.Contains("<fieldset class=\"fi-fieldset\">", form);
        Assert.Contains("aria-expanded=\"false\"", form);
        Assert.Contains("<strong>sanitized</strong>", form);
        Assert.DoesNotContain("<script>alert(1)</script>", form);
        Assert.Contains("data-fi-copy=\"Copy me\"", form);
        // The query string opens the persisted tab on first render.
        Assert.Matches("aria-selected=\"true\"[^>]*data-fi-tab=\"details\"", form);
        Assert.Contains("live:model=\"Data.Price\"", form);
    }

    [Fact]
    public async Task Wizard_validates_each_step_on_the_server()
    {
        var browser = await app.SignUp("schemas-wizard@example.test");
        var page = await browser.GetStringAsync("/admin/schema-wizards/create");
        Assert.Contains("data-fi-wizard=\"wizard-demo\"", page);
        Assert.Contains("fi-sc-wizard-header-step fi-active", page);
        var live = await LiveDriver.Find(browser, "/admin/schema-wizards/create", "panel::resource-page");
        Assert.Equal(HttpStatusCode.OK, (await live.Call("ValidateWizardStep", "wizard-demo", 0)).StatusCode);
        Assert.Contains("Name is required", live.Html);
        Assert.Contains("data-fi-wizard-error=\"0\"", live.Html);
        Assert.Equal(0, live.Effects.GetProperty("dispatches").GetArrayLength());
        // Only the step's own fields are validated: Price (step 2) is still empty.
        await live.Set(new Dictionary<string, object?> { ["Data.Name"] = "Wizard", ["Data.Email"] = "wizard@example.test" });
        await live.Call("ValidateWizardStep", "wizard-demo", 0);
        Assert.DoesNotContain("Name is required", live.Html);
        var dispatch = live.Effects.GetProperty("dispatches")[0];
        Assert.Equal("panel-wizard-step", dispatch.GetProperty("name").GetString());
        Assert.Equal(1, dispatch.GetProperty("data").GetProperty("step").GetInt32());
        await live.Call("ValidateWizardStep", "wizard-demo", 1);
        Assert.Contains("Price is required", live.Html);
        Assert.Contains("data-fi-wizard-error=\"1\"", live.Html);
        Assert.NotEqual(HttpStatusCode.OK, (await live.Call("ValidateWizardStep", "no-such-wizard", 0)).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await live.Call("ValidateWizardStep", "wizard-demo", 9)).StatusCode);
        await live.Set(new Dictionary<string, object?> { ["Data.Price"] = "10" });
        await live.Call("Save");
        Assert.Equal("/admin/schema-wizards", live.Effects.GetProperty("redirect").GetString());
        await app.AssertDatabaseHas("schema_demos", new { name = "Wizard" });
    }

    [Fact]
    public async Task View_page_renders_every_entry_and_escapes_record_data()
    {
        var browser = await app.SignUp("schemas-view@example.test");
        var owner = await UserFor("schemas-view@example.test");
        var demo = await CreateDemo(owner.Id, "<b>Viewed</b>");
        var html = await browser.GetStringAsync($"/admin/schema-demos/{demo.Id}");
        Assert.Contains("&lt;b&gt;Viewed&lt;/b&gt;", html);
        Assert.Contains("fi-sc-section fi-aside", html);
        Assert.Contains("$1,234.50", html);
        Assert.Contains("fi-badge fi-size-sm fi-color fi-color-success", html);
        Assert.Contains("aria-label=\"Yes\"", html);
        Assert.Contains("background-color:#10b981", html);
        Assert.Contains("<th scope=\"col\">Setting</th>", html);
        Assert.Contains("&quot;id&quot;: 1", html);
        Assert.Contains("Kickoff", html);
        Assert.Contains("Jan 5, 2026", html);
        Assert.Contains("<strong>Bold</strong>", html);
        Assert.DoesNotContain("<script>alert(1)</script>", html);
        Assert.DoesNotContain("href=\"javascript:", html);
        Assert.Contains("Featured record", html);
        Assert.Contains("out of 5 stars", html);
        Assert.Contains("aria-valuenow=\"100\"", html);
        Assert.Contains("No invoices yet", html);
        // Posts keep rendering their (simpler) infolist.
        var other = await app.SignUp("schemas-other@example.test");
        Assert.False((await other.GetAsync($"/admin/schema-demos/{demo.Id}")).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Panel_assets_include_schema_styles_and_scripts()
    {
        var browser = await app.SignUp("schemas-assets@example.test");
        var css = await browser.GetStringAsync("/admin/assets/panel.css");
        Assert.Contains(".fi-sc-wizard-header", css);
        Assert.Contains(".fi-callout", css);
        Assert.Contains(":where(.dark) .fi-sc-section", css);
        var js = await browser.GetStringAsync("/admin/assets/panel.js");
        Assert.Contains("panel-wizard-step", js);
    }
}
