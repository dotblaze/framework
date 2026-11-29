using System.Text.RegularExpressions;

namespace SampleApp.Tests;

[Collection("app")]
public class UiFoundationTest(BladeViewsApp app) : IClassFixture<BladeViewsApp>
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Native_components_render_safe_semantics_and_forward_live_attributes(bool enabled)
    {
        var html = await app.Render("blade-test/ui-foundation", enabled);
        Assert.DoesNotContain("<x-", html);
        Assert.Contains("&lt;encoded heading&gt;", html);
        Assert.Contains("&lt;encoded title&gt;", html);
        Assert.Contains("&lt;encoded label&gt;", html);
        Assert.Contains("<h3", html);
        Assert.Contains("ui-badge-neutral", html);
        Assert.Contains("ui-callout-danger", html);
        Assert.Contains("ui-card custom-card", html);
        Assert.Contains("aria-label=\"Breadcrumb\"", html);
        Assert.Contains("aria-hidden=\"true\"", html);
        Assert.Contains("max=\"100\"", html);
        Assert.Contains("live:model.change=\"Volume\"", html);
        Assert.Contains("live:model=\"Bold\"", html);
        Assert.Equal(enabled, Regex.Match(html, "<details[^>]*>").Value.Contains(" open"));
        foreach (var name in new[] { "radio", "slider", "switch", "toggle" })
        {
            var tag = Regex.Match(html, $"<input[^>]*id=\"foundation-{name}\"[^>]*>").Value;
            Assert.NotEmpty(tag);
            Assert.Equal(enabled, tag.Contains(" disabled"));
            if (name != "slider") Assert.Equal(enabled, tag.Contains(" checked"));
            if (name == "switch") Assert.Contains("role=\"switch\"", tag);
        }
    }
}
