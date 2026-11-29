namespace SampleApp.Tests;

[Collection("app")]
public class UiCompleteTest(BladeViewsApp app) : IClassFixture<BladeViewsApp>
{
    [Fact]
    public async Task Complex_templates_encode_text_and_preserve_accessible_form_attributes()
    {
        var html = await app.Render("blade-test/ui-complete", "?page={page}");
        Assert.DoesNotContain("<x-", html);
        Assert.Contains("href=\"?page=3\"", html);
        Assert.Contains("&lt;unsafe&gt;", html);
        Assert.DoesNotContain("<unsafe>", html);
        Assert.Contains("aria-labelledby=\"test-modal-title\"", html);
        Assert.Contains("aria-label=\"Indonesia\"", html);
        Assert.Contains("autocomplete=\"one-time-code\"", html);
        Assert.Contains("maxlength=\"6\"", html);
        Assert.Contains("value=\"012345\"", html);
        Assert.Contains("list=\"test-auto-options\"", html);
        Assert.Contains("live:model=\"City\"", html);
        Assert.Contains("&lt;script&gt;unsafe&lt;/script&gt;", html);
        Assert.Contains("disabled", html);
    }

    [Theory]
    [InlineData("javascript:alert(1)//{page}")]
    [InlineData("//evil.test/{page}")]
    [InlineData("data:text/html,{page}")]
    public async Task Pagination_rejects_executable_and_protocol_relative_urls(string url)
    {
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => app.Render("blade-test/ui-complete", url));
    }
}
