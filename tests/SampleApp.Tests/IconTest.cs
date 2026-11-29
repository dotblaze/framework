using AngleSharp.Html.Parser;

namespace SampleApp.Tests;

public record IconData(bool Enabled, string Label);

[Collection("app")]
public class IconTest(BladeViewsApp app) : IClassFixture<BladeViewsApp>
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Installed_package_is_discovered_and_renders_icons_in_blade(bool enabled)
    {
        var html = await app.Render("blade-test/icons", new IconData(enabled, "<Favourite> & \"saved\""));
        var document = new HtmlParser().ParseDocument(html);
        var icons = document.QuerySelectorAll("svg");
        Assert.Equal(5, icons.Length);
        Assert.DoesNotContain("<x-", html);
        Assert.Equal("h-6 w-6 text-red-600", icons[0].GetAttribute("class"));
        Assert.Equal(enabled, icons[0].HasAttribute("hidden"));
        Assert.Equal("forwarded", icons[0].GetAttribute("data-test"));
        Assert.Equal("true", icons[0].GetAttribute("aria-hidden"));
        Assert.Equal("Favourite", icons[1].GetAttribute("aria-label"));
        Assert.False(icons[1].HasAttribute("aria-hidden"));
        Assert.Equal("1", icons[2].GetAttribute("stroke-width"));
        Assert.Equal("feather feather-heart feather-custom", icons[3].GetAttribute("class"));
        Assert.False(icons[3].HasAttribute("aria-hidden"));
        Assert.Equal("<Favourite> & \"saved\"", icons[4].GetAttribute("aria-label"));
        Assert.Contains("Still a view", document.QuerySelector("span.badge")!.TextContent);
    }
}
