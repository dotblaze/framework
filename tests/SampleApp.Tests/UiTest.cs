using System.Net;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using DotBlaze;
using Microsoft.Extensions.DependencyInjection;

namespace SampleApp.Tests;

[Collection("app")]
public class BuiltInUiTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Catalog_and_live_components_render_without_published_templates()
    {
        using var browser = app.Browser();
        var html = await browser.GetStringAsync("/ui");
        Assert.DoesNotContain("<x-", html);
        Assert.Contains("ui-button", html);
        Assert.Contains("data-ui-picker=", html);
        Assert.Contains("data-ui-rich-editor", html);
        Assert.Contains("ui-combobox", html);
    }
}

[Collection("app")]
public class UiRenderingTest(BladeViewsApp app) : IClassFixture<BladeViewsApp>
{
    [Fact]
    public async Task Local_override_takes_priority_over_package_default()
    {
        var html = await app.Render("blade-test/ui-override");
        Assert.Contains("data-ui-test-override", html);
        Assert.Contains("id=\"custom-text\"", html);
        Assert.Contains(">Custom text</p>", html);
        Assert.DoesNotContain("<x-", html);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Components_forward_attributes_slots_and_conditional_booleans(bool enabled)
    {
        var html = await app.Render("blade-test/ui", enabled);
        Assert.DoesNotContain("<x-", html);
        Assert.Contains("class=\"ui-field custom-field\"", html);
        Assert.Contains("for=\"test-name\"", html);
        Assert.Contains("id=\"test-name-description\"", html);
        Assert.Contains("id=\"test-name-error\" class=\"ui-error custom-error\" role=\"alert\">&lt;bad&gt;", html);
        Assert.Contains("<label for=\"test-name\" class=\"ui-label custom-label\">", html);
        Assert.Contains("id=\"test-name-description\" class=\"ui-description custom-description\"", html);
        Assert.DoesNotContain("label-class=", html);
        Assert.DoesNotContain("description-class=", html);
        Assert.DoesNotContain("error-class=", html);
        Assert.Contains("class=\"ui-control custom-input\"", html);
        Assert.Contains("value=\"&lt;unsafe&gt;\"", html);
        Assert.Contains("live:model.blur=\"Name\"", html);
        Assert.Contains("aria-describedby=\"test-name-description test-name-error\"", html);
        Assert.Contains("rows=\"7\"", html);
        Assert.Contains(">&lt;unsafe&gt;</textarea>", html);
        Assert.Contains("<option value=\"one\">One</option>", html);
        Assert.Contains("class=\"ui-button ui-button-danger custom-button\"", html);
        Assert.Contains("live:click=\"Save\"", html);
        Assert.Contains("live:loading.remove", html);
        Assert.Contains("role=\"status\">Saving</span>", html);
        Assert.Contains("class=\"ui-button ui-button-ghost ui-button-sm\"", html);
        Assert.DoesNotContain("variant=", html);
        Assert.DoesNotContain("size=", html);
        Assert.DoesNotContain(" loading=", Regex.Match(html, "<button[^>]*id=\"test-button\"[^>]*>").Value);
        var wrapper = Regex.Match(html, "<div class=\"ui-combobox[^>]*>").Value;
        Assert.StartsWith("<div class=\"ui-combobox max-w-sm\" data-ui-combobox data-placeholder=\"Search tags\" data-empty=\"Nothing found\"", wrapper);
        Assert.Contains("data-control-class=\"rounded-2xl\" data-listbox-class=\"shadow-xl\"", wrapper);
        Assert.Contains("data-option-class=\"py-3\" data-chip-class=\"rounded-full\" live:ignore.self>", wrapper);
        Assert.Contains("<div class=\"ui-combobox-ui\" live:ignore></div>", html);
        var combo = Regex.Match(html, "<select[^>]*id=\"test-combo\"[^>]*>").Value;
        Assert.Contains("class=\"ui-control rounded-2xl\"", combo);
        Assert.DoesNotContain("max-w-sm", combo);
        Assert.DoesNotContain("-class=", combo);
        Assert.Contains(" multiple", combo);
        Assert.Contains("live:model=\"Tags\"", combo);
        Assert.DoesNotContain("placeholder=", combo);
        Assert.DoesNotContain("empty=", combo);
        foreach (var id in new[] { "test-name", "test-check", "test-button", "test-combo" })
        {
            var tag = Regex.Match(html, $"<[^>]+id=\"{id}\"[^>]*>").Value;
            Assert.NotEmpty(tag);
            Assert.Equal(enabled, tag.Contains(" disabled"));
            if (id == "test-check") Assert.Equal(enabled, tag.Contains(" checked"));
        }
        Assert.Contains("id=\"test-minimized\" disabled", html);
        Assert.Contains("type=\"button\"", html);
        Assert.Contains("&lt;AB&gt;", html);
        Assert.Contains("aria-label=\"Profile\"", html);
        Assert.Contains("alt=\"Profile photo\"", html);
        Assert.Contains("src=\"/photo.jpg\"", html);
        Assert.DoesNotContain("initials=", html);
    }
}

[Collection("app")]
public class UiLiveTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Component_resolves_to_package_without_local_override()
    {
        await app.Run(() =>
        {
            var services = ServiceScope.Current;
            var context = new Microsoft.AspNetCore.Mvc.ActionContext(
                new DefaultHttpContext { RequestServices = services },
                new Microsoft.AspNetCore.Routing.RouteData(),
                new Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor());
            var found = services.GetRequiredService<Microsoft.AspNetCore.Mvc.ViewEngines.ICompositeViewEngine>()
                .FindView(context, "components/ui/button", false);
            Assert.True(found.Success);
            Assert.Equal("/components/button.cshtml", found.View.Path);
            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Each_helper_emits_only_its_own_assets(bool ui)
    {
        var response = await app.Server.SendAsync(context =>
        {
            context.Request.Method = "GET";
            context.SetEndpoint(new Endpoint(async http =>
            {
                var tags = ui ? DotBlaze.UI.UI.Scripts() : DotBlaze.Live.Scripts();
                using var writer = new StringWriter();
                tags.WriteTo(writer, HtmlEncoder.Default);
                await http.Response.WriteAsync(writer.ToString());
            }, EndpointMetadataCollection.Empty, "Asset helper"));
        });
        Assert.Equal(200, response.Response.StatusCode);
        var html = await new StreamReader(response.Response.Body).ReadToEndAsync();
        Assert.Equal(ui, html.Contains("/js/ui-components.js"));
        Assert.Equal(!ui, html.Contains("/_live/live.js"));
        Assert.Equal(!ui, html.Contains("live-token"));
    }

    [Fact]
    public async Task Layout_loads_live_and_ui_assets_in_dependency_order()
    {
        using var browser = app.Browser();
        var html = await browser.GetStringAsync("/ui");
        var urls = Regex.Matches(html, """(?:src|href)="(/(?:_live/|js/ui-|vendor/ui/)[^"]+)"\s*(?:defer>|/>)""")
            .Select(match => match.Groups[1].Value).ToArray();
        Assert.All(urls, url => Assert.Contains("?v=", url));
        Assert.Equal(new[]
        {
            "/_live/live.js",
            "/js/ui-combobox.js",
            "/js/ui-components.js",
            "/vendor/ui/purify.js",
            "/vendor/ui/marked.js",
            "/vendor/ui/turndown.js",
            "/vendor/ui/quill.js",
            "/vendor/ui/quill.css",
            "/vendor/ui/chart.js",
            "/vendor/ui/flatpickr.js",
            "/vendor/ui/flatpickr.css",
            "/vendor/ui/sortable.js",
            "/js/ui-widgets.js",
        }, urls.Select(url => url.Split('?')[0]));

        foreach (var url in urls)
        {
            using var response = await browser.GetAsync(url);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains(url.Contains(".css?") ? "text/css" : "javascript", response.Content.Headers.ContentType!.MediaType!);
        }
    }

    [Fact]
    public async Task Demo_validates_and_round_trips_every_control_without_persistence()
    {
        var live = await LiveDriver.Find(app.Browser(), "/ui", "ui-form");
        Assert.Equal(HttpStatusCode.OK, (await live.Call("Save")).StatusCode);
        Assert.Contains("id=\"ui-name-error\"", live.Html);
        Assert.Contains("aria-invalid=\"true\"", live.Html);
        Assert.Equal("", (string?)live.Data["Status"]);

        Assert.Equal(HttpStatusCode.OK, (await live.Set(new { DisplayName = "<Ada>", Bio = "<hello>", Visibility = "public", Languages = new[] { "id", "jv" }, Updates = true }, ("Save", []))).StatusCode);
        Assert.Equal("<Ada>", (string?)live.Data["DisplayName"]);
        Assert.Equal("<hello>", (string?)live.Data["Bio"]);
        Assert.Equal("public", (string?)live.Data["Visibility"]);
        Assert.True((bool)live.Data["Updates"]!);
        Assert.Equal(["id", "jv"], live.Data["Languages"]!.AsArray().Select(value => (string?)value));
        Assert.Contains("<option value=\"jv\" selected=\"selected\">Javanese</option>", live.Html);
        Assert.Contains("Validated.", (string?)live.Data["Status"]);
        Assert.DoesNotContain("id=\"ui-name-error\"", live.Html);
        Assert.Contains("&lt;Ada&gt;", live.Html);
        Assert.DoesNotContain("<hello>", live.Html);

        await live.Set(new { Visibility = "forged", Languages = new[] { "id", "xx" }, Updates = false }, ("Save", []));
        Assert.Contains("Choose private or public.", live.Html);
        Assert.Contains("Choose languages from the list.", live.Html);
        await live.Set(new { Visibility = "public", Languages = Array.Empty<string>() }, ("Save", []));
        Assert.Contains("Choose at least one language.", live.Html);
        Assert.Equal("", (string?)live.Data["Status"]);
        Assert.False((bool)live.Data["Updates"]!);
    }
}
