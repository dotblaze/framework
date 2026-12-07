using System.Text.RegularExpressions;

namespace SampleApp.Tests;

/// <summary>The Filament-style theme: color modifiers on colored components and the tokens the panel relies on.</summary>
[Collection("app")]
public class UiThemeTest(BlogApp app) : IClassFixture<BlogApp>
{
    static string Tag(string html, string text) => Regex.Match(html, $"<[a-z]+ [^>]*>\\s*{Regex.Escape(text)}").Value;

    [Fact]
    public async Task Color_attribute_adds_a_color_modifier_and_is_not_forwarded()
    {
        using var browser = app.Browser();
        var html = await browser.GetStringAsync("/ui");
        Assert.Contains("class=\"ui-button ui-button-primary ui-color-success\"", Tag(html, "Approve"));
        Assert.Contains("class=\"ui-button ui-button-secondary ui-color-danger\"", Tag(html, "Revoke"));
        Assert.Contains("class=\"ui-button ui-button-link\"", Tag(html, "Link"));
        Assert.Contains("class=\"ui-badge ui-badge-info\"", Tag(html, "Scheduled"));
        Assert.Contains("class=\"ui-badge ui-badge-neutral ui-color-primary\"", Tag(html, "Featured"));
        Assert.Contains("ui-callout ui-callout-neutral ui-color-warning", html);
        Assert.Contains("class=\"ui-toast ui-color-success\"", html);
        Assert.Contains("class=\"ui-icon ui-color-danger\"", html);
        Assert.DoesNotContain(" color=\"", html);
        // Existing markup without a color is unchanged.
        Assert.Contains("class=\"ui-button ui-button-primary\"", Tag(html, "Save changes"));
        Assert.Contains("class=\"ui-badge ui-badge-neutral\"", Tag(html, "Draft"));
    }

    [Fact]
    public async Task Stylesheet_defines_palettes_dark_mode_and_panel_tokens()
    {
        var css = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "../../../../../src/DotBlaze.UI/assets/ui.css"));
        foreach (var color in new[] { "gray", "primary", "danger", "success", "warning", "info" })
        {
            Assert.Contains($".ui-color-{color}", css);
            Assert.Contains($"--ui-{color}-600: var(--{color}-600,", css);
        }
        Assert.Contains("--ui-primary-500: var(--primary-500, #f59e0b)", css);
        Assert.Contains(".dark {", css);
        foreach (var name in new[] { ".ui-control", ".ui-field", ".ui-label", ".ui-error", ".ui-table-scroll", "--ui-accent:", "--ui-accent-content:", "--ui-ring:" })
            Assert.Contains(name, css);
        Assert.Equal(css, await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "../../../../../samples/SampleApp/resources/css/ui.css")));
    }
}
