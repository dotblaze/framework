using System.Text.RegularExpressions;
using DotBlaze;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.Extensions.DependencyInjection;

namespace SampleApp.Tests;

public record BladeData(string? Name, int Count, bool On, string Html, List<string> Tags, string? Nickname = null);

/// <summary>The sample app plus the Blade views in tests/SampleApp.Tests/resources/views/blade-test.</summary>
public class BladeViewsApp : BlogApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services => services.AddControllersWithViews().ConfigureApplicationPartManager(manager =>
        {
            var assembly = typeof(BladeViewsApp).Assembly;
            foreach (var part in ApplicationPartFactory.GetApplicationPartFactory(assembly).GetApplicationParts(assembly))
                manager.ApplicationParts.Add(part);
        }));
    }

    /// <summary>Render a view and collapse whitespace, so assertions can ignore indentation.</summary>
    public Task<string> Render(string view, object? model = null) => Run(async () =>
        Regex.Replace(await ServiceScope.Current.GetRequiredService<IViewRenderer>().Render(view, model), @"\s+", " ").Trim());
}

[Collection("app")]
public class BladeTest(BladeViewsApp app) : IClassFixture<BladeViewsApp>
{
    public record SeoPage(DotBlaze.SEO.Metadata Site, Uri Canonical, string? Title);

    [Fact]
    public async Task Seo_metadata_is_scoped_to_each_render()
    {
        var site = new DotBlaze.SEO.Metadata("Default", "Books & more");
        const string title = "First \"quote\" </script><script>";
        var first = await app.Render("blade-test/seo", new SeoPage(site, new("https://example.test/one"), title));
        var second = await app.Render("blade-test/seo", new SeoPage(site, new("https://example.test/two"), null));
        Assert.DoesNotContain("First", second);
        Assert.DoesNotContain("/one", second);
        foreach (var (html, slug, expected) in new[] { (first, "one", title), (second, "two", site.Site) })
        {
            Assert.Single(Regex.Matches(html, "rel=\"canonical\""));
            Assert.Contains($"<link rel=\"canonical\" href=\"https://example.test/{slug}\">", html);
            Assert.Contains($"<title>{System.Net.WebUtility.HtmlEncode(expected)}</title>", html);
            Assert.Contains("content=\"Books &amp; more\"", html);
            Assert.Single(Regex.Matches(html, "</script>"));
            using var data = System.Text.Json.JsonDocument.Parse(Regex.Match(html, "<script[^>]*>(.*?)</script>").Groups[1].Value);
            Assert.Equal(expected, data.RootElement.GetProperty("name").GetString());
            Assert.Equal("Article", data.RootElement.GetProperty("@type").GetString());
        }
    }

    [Fact]
    public async Task Loops_have_a_loop_variable_and_blade_control_flow()
    {
        var html = await app.Render("blade-test/loops", new List<string> { "Ada", "Grace", "Linus" });

        Assert.Contains("<li>1/3 Ada first </li>", html);
        Assert.Contains("<li>2/3 Grace </li>", html);
        Assert.Contains("<li>3/3 Linus last </li>", html);
        Assert.Contains("nested: 1x2 1y2 2x2 2y2 </p>", html);
        Assert.Contains("forelse-empty: none </p>", html);
        Assert.Contains("forelse-full: 7 </p>", html);
        Assert.Contains("for: 0 1 2 </p>", html);
        Assert.Contains("while: w0 w1 </p>", html);
        Assert.Contains("break: 1 3 </p>", html);
        Assert.Contains("switch: three </p>", html);
    }

    [Fact]
    public async Task Conditionals_echoes_and_attribute_helpers()
    {
        var html = await app.Render("blade-test/conditionals",
            new BladeData("Ada", 3, On: true, Html: "<b>bold</b>", Tags: ["a", "<b>"]));

        Assert.Contains("echo: &lt;b&gt;bold&lt;/b&gt; raw: <b>bold</b>", html);   // {{ }} escapes, {!! !!} does not
        Assert.Contains("if: medium </p>", html);
        Assert.Contains("unless: </p>", html);
        Assert.Contains("isset: named </p>", html);
        Assert.Contains("empty: </p>", html);
        Assert.Contains("env: testing-env </p>", html);
        Assert.Contains("auth: guest </p>", html);
        Assert.Contains("<input type=\"checkbox\" checked=\"checked\" />", html);      // false leaves the attribute out
        Assert.Contains("<div class=\"base on\"></div>", html);
        Assert.Contains("var tags = [\"a\",\"\\u003Cb\\u003E\"];", html);           // @json is safe in a script
        Assert.Contains("literal: {{ vue }} @if ada@example.com", html);
        Assert.Contains("<button @click=\"open = true\">", html);                   // Alpine shorthand is untouched
        Assert.Contains("<p>{{ raw }} @if</p>", html);
        Assert.DoesNotContain("hidden comment", html);
        Assert.Contains("error: </p>", html);
        Assert.Contains("role=\"alert\"", html);                                     // components work in Blade views
        Assert.Contains("bg-green-100", html);
        Assert.Contains("<span>Ada</span>", html);
        Assert.Contains("<span class=\"badge mt-1\" role=\"status\">* 3 items</span>", html);   // a Blade component view

        var other = await app.Render("blade-test/conditionals", new BladeData(null, 0, On: false, Html: "", Tags: []));
        Assert.Contains("if: small </p>", other);
        Assert.Contains("unless: off </p>", other);
        Assert.Contains("isset: </p>", other);
        Assert.Contains("empty: no-tags </p>", other);
        Assert.Contains("<input type=\"checkbox\" disabled=\"disabled\" />", other);
        Assert.Contains("<div class=\"base off\"></div>", other);
    }

    [Fact]
    public async Task Layouts_sections_stacks_includes_and_once()
    {
        var html = await app.Render("blade-test/page", "Hello");

        Assert.StartsWith("<title>Hello</title> <aside>page sidebar</aside> <main>Page Hello</main>", html);
        Assert.Contains("<span>partial one</span> <span>partial two</span> <span>partial three</span>", html);
        Assert.DoesNotContain("never", html);                                        // includeUnless, and the unused section
        // @prepend goes first; the partial's @once push appears once.
        Assert.Contains("<script src=\"/first.js\"></script> <script src=\"/page.js\"></script> <script src=\"/partial.js\"></script> <footer>", html);
        Assert.Single(Regex.Matches(html, "partial.js"));
        Assert.EndsWith("<footer>&lt;no footer&gt;</footer>", html);                  // @yield defaults are escaped
    }

    [Theory]
    [InlineData("blade-test.page")]
    [InlineData("blade-test/page")]
    public async Task Blade_view_names_accept_dots_and_slashes(string name)
    {
        var expected = await app.Render("blade-test/page", "Hello");
        Assert.Equal(expected, await app.Render(name, "Hello"));
        Assert.Equal(expected, await app.Render("blade-test/named-partial", name));
    }

    [Fact]
    public async Task Explicit_blade_source_paths_render_like_logical_names()
    {
        var expected = await app.Render("blade-test/page", "Hello");
        Assert.Equal(expected, await app.Render("/resources/views/blade-test/page.blade.html", "Hello"));
    }

    [Fact]
    public void Compiled_package_views_keep_blade_source_identifiers()
    {
        foreach (var assembly in new[] { typeof(BladeViewsApp).Assembly, typeof(DotBlaze.Panel.PanelViews).Assembly, typeof(DotBlaze.UI.UI).Assembly })
        {
            var views = new Microsoft.AspNetCore.Razor.Hosting.RazorCompiledItemLoader().LoadItems(assembly);
            Assert.NotEmpty(views);
            // Shared imports retain the reserved compiler identifier; they are not renderable templates.
            Assert.All(views.Where(view => !Path.GetFileName(view.Identifier).StartsWith("_ViewImports.", StringComparison.Ordinal)),
                view => Assert.EndsWith(".blade.html", view.Identifier));
        }
    }

    [Fact]
    public async Task A_blade_layout_can_yield_the_child_body()
    {
        var html = await app.Render("blade-test/body-child");

        Assert.Equal("<title>Default title</title> <aside>default sidebar</aside> <p>blade body</p> <footer>&lt;no footer&gt;</footer>", html);
    }
}
