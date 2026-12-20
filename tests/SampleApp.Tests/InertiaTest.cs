using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AngleSharp.Html.Parser;
using DotBlaze;
using Microsoft.AspNetCore.Http;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class InertiaTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Theory]
    [InlineData("inertia-react")]
    [InlineData("inertia-vue")]
    public async Task Initial_page_partial_visits_and_redirected_validation(string client)
    {
        using var browser = await app.SignUp(client + "@example.test");
        var url = "/_visit/" + client;
        using var initial = await browser.GetAsync(url);
        Assert.Contains("X-Inertia", initial.Headers.Vary);
        Assert.True(initial.Headers.CacheControl!.NoStore);
        using var html = await new HtmlParser().ParseDocumentAsync(await initial.Content.ReadAsStringAsync());
        var data = html.QuerySelector("#app")!.GetAttribute("data-page")!;
        var page = JsonSerializer.Deserialize<JsonElement>(data);
        Assert.Equal("Posts", page.GetProperty("component").GetString());
        Assert.Equal(url, page.GetProperty("url").GetString());
        var props = page.GetProperty("props");
        var token = props.GetProperty("csrfToken").GetString();
        Assert.False(string.IsNullOrEmpty(token));
        browser.DefaultRequestHeaders.Add("X-Inertia", "true");
        var body = new { client, title = "", body = "Sample" };
        using var denied = await browser.PostAsJsonAsync("/_visit/save", body);
        Assert.False(denied.IsSuccessStatusCode);
        Assert.Null(denied.Headers.Location);
        browser.DefaultRequestHeaders.Add("RequestVerificationToken", token);
        using var invalid = await browser.PostAsJsonAsync("/_visit/save", body);
        Assert.Equal(HttpStatusCode.SeeOther, invalid.StatusCode);
        Assert.Equal(url, invalid.Headers.Location!.OriginalString);

        browser.DefaultRequestHeaders.Add("X-Inertia-Version", "stale");
        using var stale = await browser.GetAsync(url + "?edit=3");
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(url + "?edit=3", Assert.Single(stale.Headers.GetValues("X-Inertia-Location")));
        browser.DefaultRequestHeaders.Remove("X-Inertia-Version");
        browser.DefaultRequestHeaders.Add("X-Inertia-Version", page.GetProperty("version").GetString());
        browser.DefaultRequestHeaders.Add("X-Inertia-Partial-Component", "Posts");
        browser.DefaultRequestHeaders.Add("X-Inertia-Partial-Data", "posts,user");
        browser.DefaultRequestHeaders.Add("X-Inertia-Partial-Except", "user");
        using var partial = await browser.GetAsync(url);
        Assert.Equal("true", Assert.Single(partial.Headers.GetValues("X-Inertia")));
        var values = (await partial.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("props");
        Assert.True(values.TryGetProperty("posts", out _));
        Assert.False(values.TryGetProperty("user", out _));
        Assert.False(values.TryGetProperty("client", out _));
        Assert.Equal("Enter a title and body.", values.GetProperty("errors").GetProperty("post").GetString());
        browser.DefaultRequestHeaders.Remove("X-Inertia-Partial-Component");
        browser.DefaultRequestHeaders.Add("X-Inertia-Partial-Component", "Other");
        var full = (await browser.GetFromJsonAsync<JsonElement>(url)).GetProperty("props");
        Assert.True(full.TryGetProperty("user", out _));
        Assert.Empty(full.GetProperty("errors").EnumerateObject());
    }

    [Theory]
    [InlineData("//example.test")]
    [InlineData("https://example.test")]
    [InlineData("/\\example.test")]
    public void Redirects_and_scripts_require_local_paths(string unsafePath)
    {
        var context = new DefaultHttpContext();
        Assert.Throws<ArgumentException>(() => Inertia.SeeOther(context, unsafePath));
        Assert.Throws<ArgumentException>(() => Inertia.Page(context, "Posts", () => new { }, unsafePath, "v1"));
    }
}
