using System.Net;
using System.Text.Json.Nodes;
using DotBlaze;
using DotBlaze.Testing;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Models;

namespace SampleApp.Tests;

[Collection("app")]
public class JsonApiTest(BlogApp app) : IClassFixture<BlogApp>
{
    async Task<(User Author, Post First, Post Second)> Posts()
    {
        await app.RefreshDatabase();
        return await app.Run(async () =>
        {
            var author = await User.Factory().Create();
            var first = await Post.Factory().For(author).Set(new { Title = "First", Body = "one two three" }).Create();
            var second = await Post.Factory().For(author).Set(new { Title = "Second", Body = "x" }).Create();
            await DB.Table("tags").Insert(new { name = "dotnet", user_id = author.Id });
            var tag = await Tag.Where(t => t.Name == "dotnet").FirstOrFail();
            await first.Load(p => p.Tags);
            first.Tags.Add(tag);
            await first.Save();
            return (author, first, second);
        });
    }

    [Fact]
    public async Task A_resource_has_a_type_id_attributes_and_links()
    {
        var (_, post, _) = await Posts();
        var response = (await app.Client().GetJson($"/api/json/posts/{post.Id}")).AssertOk();
        Assert.Equal("application/vnd.api+json", response.Response.Content.Headers.ContentType!.ToString());
        response.AssertJsonPath("data.type", "posts").AssertJsonPath("data.id", post.Id.ToString())
            .AssertJsonPath("data.attributes.title", "First").AssertJsonPath("data.attributes.wordCount", 3)
            .AssertJsonMissingPath("data.relationships").AssertJsonMissingPath("included").AssertJsonMissingPath("data.attributes.userId");
        Assert.EndsWith($"/api/json/posts/{post.Id}", response.Json()!["data"]!["links"]!["self"]!.ToString());
    }

    [Fact]
    public async Task Relationships_and_fields_are_included_on_request()
    {
        var (author, first, second) = await Posts();
        var body = (await app.Client().GetJson("/api/json/posts?include=author.posts,tags&fields[posts]=title&page=1")).AssertOk().Json()!;
        var data = body["data"]!.AsArray();
        Assert.Equal([second.Id.ToString(), first.Id.ToString()], data.Select(d => d!["id"]!.ToString()));
        Assert.Equal(["title"], data[0]!["attributes"]!.AsObject().Select(a => a.Key));
        Assert.Equal(author.Id.ToString(), data[0]!["relationships"]!["author"]!["data"]!["id"]!.ToString());
        Assert.Empty(data[0]!["relationships"]!["tags"]!["data"]!.AsArray());
        Assert.Equal("tags", data[1]!["relationships"]!["tags"]!["data"]![0]!["type"]!.ToString());

        // The author once, and the author's posts not again: they are in "data".
        var included = body["included"]!.AsArray();
        Assert.Equal(["authors", "tags"], included.Select(i => i!["type"]!.ToString()).Order());
        var user = included.Single(i => i!["type"]!.ToString() == "authors")!;
        Assert.Equal(2, user["relationships"]!["posts"]!["data"]!.AsArray().Count);
        Assert.DoesNotContain(author.Email, body.ToJsonString());
        Assert.Equal(2, (int)body["meta"]!["total"]!);
        Assert.Contains("include=author.posts", Uri.UnescapeDataString(body["links"]!["first"]!.ToString()));
        Assert.True(body["links"]!.AsObject().ContainsKey("next"));
    }

    [Theory]
    [InlineData("comments", "\"comments\" cannot be included")]
    [InlineData("author.password", "\"author.password\" cannot be included")]
    [InlineData("author.posts.author.posts", "up to 3 levels")]
    public async Task An_unknown_or_too_deep_include_is_a_400(string include, string message)
    {
        await Posts();
        var response = await app.Client().GetJson("/api/json/posts?include=" + include);
        response.AssertStatus(400).AssertJsonPath("errors.0.source.parameter", "include");
        Assert.Contains(message, response.Json()!["errors"]![0]!["detail"]!.ToString());
    }

    [Fact]
    public async Task Relationships_load_with_one_query_also_for_untracked_models()
    {
        await Posts();
        var queries = 0;
        await app.Run(async () =>
        {
            var posts = await Post.Query().AsNoTracking().Get();
            var http = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = ServiceScope.Current };
            http.Request.QueryString = new("?include=nothing");
            http.Response.Body = new MemoryStream();
            using var listening = Instrumentation.Listen<QueryExecuted>(_ => queries++);
            await new Resources.PostResource().Many(posts).Include("author").IgnoreQuery().Status(202).WithMeta(new { ok = true })
                .ExecuteResultAsync(new(http, new(), new()));
            http.Response.Body.Position = 0;
            var body = (await JsonNode.ParseAsync(http.Response.Body))!;
            Assert.Equal(202, http.Response.StatusCode);
            Assert.Single(body["included"]!.AsArray());
            Assert.True((bool)body["meta"]!["ok"]!);
        });
        Assert.Equal(1, queries);
    }
}

public sealed class OriginOnlyApp : BlogApp
{
    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("session:csrf:origin_only", "true");
        builder.UseSetting("session:csrf:allow_same_site", "true");
    }
}

[Collection("app")]
public class RequestOriginTest(BlogApp app) : IClassFixture<BlogApp>
{
    static async Task<int> Post(BlogApp app, params string[] site)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/login") { Content = new FormUrlEncodedContent([]) };
        foreach (var value in site) request.Headers.TryAddWithoutValidation("Sec-Fetch-Site", value);
        return (int)(await app.Browser().SendAsync(request)).StatusCode;
    }

    [Fact]
    public async Task A_same_origin_request_needs_no_token()
    {
        Assert.Equal(302, await Post(app, "same-origin"));   // past the CSRF check: back with validation errors
        foreach (var site in new[] { "cross-site", "same-site", "none", "", "Same-Origin, x" }) Assert.Equal(419, await Post(app, site));
        Assert.Equal(419, await Post(app, "same-origin", "cross-site"));
        Assert.Equal(419, await Post(app));

        // A valid token still works, whatever the browser says or does not say.
        (await app.Client().WithHeader("Sec-Fetch-Site", "cross-site").Post("/login", new { })).AssertRedirect();
    }

    [Fact]
    public async Task Origin_only_ignores_tokens()
    {
        using var strict = new OriginOnlyApp();
        Assert.Equal(302, await Post(strict, "same-origin"));
        Assert.Equal(302, await Post(strict, "same-site"));
        Assert.Equal(403, await Post(strict, "cross-site"));
        (await strict.Client().Post("/login", new { })).AssertStatus(403);
    }
}
