using System.Net;
using System.Text.Json;
using DotBlaze;
using Microsoft.AspNetCore.Http;
using SampleApp.Models;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class CoreContractTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Resources_project_loaded_fields_and_keep_versioned_links()
    {
        const string email = "reader@resource.test";
        var browser = await app.SignUp(email);
        browser.DefaultRequestHeaders.Add("Accept", "application/json");
        var guest = app.Browser();
        guest.DefaultRequestHeaders.Add("Accept", "application/json");
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync("/api/v1/mine")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/api/v3/mine")).StatusCode);
        var missing = await browser.GetAsync("/api/errors/missing");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Contains("json", missing.Content.Headers.ContentType?.MediaType);
        var empty = await browser.GetAsync("/api/v1/mine");
        Assert.Equal("Tue, 01 Jan 2030 00:00:00 GMT", Assert.Single(empty.Headers.GetValues("Sunset")));
        Assert.Contains("/api/v2/mine", Assert.Single(empty.Headers.GetValues("Link")));
        Assert.Empty(JsonSerializer.Deserialize<JsonElement>(await empty.Content.ReadAsStringAsync()).GetProperty("data").EnumerateArray());
        var id = await app.Run(async () =>
        {
            var output = new StringWriter();
            await Artisan.Call("route:list", output);
            Assert.Contains("api.v1.mine", output.ToString());
            Assert.Contains("successor=/api/v2/mine", output.ToString());
            Assert.Throws<ArgumentException>(() => Route.Version(1, () => { }, successor: "//other.test"));
            var user = await User.Where(u => u.Email == email).FirstOrFail();
            for (var i = 0; i < 3; i++)
                await new Post { UserId = user.Id, Title = "Article " + i, Body = "private" }.Save();
            return user.Id;
        });
        await app.Run(async () =>
        {
            var posts = Post.Where(p => p.UserId == id);
            var resource = new ApiResource<Post>(p => new { p.Title, author = ApiResource<Post>.WhenLoaded(p, nameof(Post.User), () => p.User!.Email) });
            Assert.Contains("null", JsonSerializer.Serialize(resource.One(await posts.FirstOrFail())));
            var items = await posts.With(p => p.User).Get();
            int queries = 0;
            using var listener = Instrumentation.Listen<QueryExecuted>(_ => queries++);
            var json = JsonSerializer.Serialize(resource.Many(items));
            Assert.Contains(email, json);
            Assert.DoesNotContain("private", json);
            Assert.Equal(0, queries);
        });
        foreach (var path in new[] { "/api/v1/mine", "/api/v2/mine" })
        {
            var first = JsonSerializer.Deserialize<JsonElement>(await browser.GetStringAsync(path + "?filter=name"));
            Assert.Equal(2, first.GetProperty("data").GetArrayLength());
            var next = first.GetProperty("links").GetProperty("next").GetString()!;
            Assert.Contains(path, next);
            Assert.Contains("filter=name", next);
            var last = JsonSerializer.Deserialize<JsonElement>(await browser.GetStringAsync(next));
            Assert.Equal(3, last.GetProperty("meta").GetProperty("total").GetInt32());
            Assert.Single(last.GetProperty("data").EnumerateArray());
            Assert.False(last.GetProperty("links").TryGetProperty("next", out var link) && link.ValueKind != JsonValueKind.Null);
        }
    }

    [Fact]
    public Task Receipts_rollback_on_failure_and_expire_per_scope() => app.Run(async () =>
    {
        using var clock = Date.Freeze(Date.UtcNow);
        var calls = 0;
        var baseline = await DB.Table("api_receipts").Count();
        async Task<int> Send(int status, string tenant = "team", string user = "user", string path = "/submit")
        {
            var middleware = new Idempotency(_ => Task.FromResult<(string, string)?>((tenant, user)));
            var context = new DefaultHttpContext();
            context.Request.Method = "POST";
            context.Request.Path = path;
            context.Request.Headers["Idempotency-Key"] = "trial";
            context.Request.Body = new MemoryStream("{}"u8.ToArray());
            context.Response.Body = new MemoryStream();
            await middleware.Handle(context, async () =>
            {
                calls++;
                if (status == 500) throw new IOException();
                context.Response.StatusCode = status;
                context.Response.ContentType = "application/json";
                await context.Response.Body.WriteAsync("{}"u8.ToArray());
            });
            return context.Response.StatusCode;
        }
        Assert.Equal(422, await Send(422));
        await Assert.ThrowsAsync<IOException>(() => Send(500));
        Assert.Equal(baseline, await DB.Table("api_receipts").Count());
        Assert.Equal(201, await Send(201));
        Assert.Equal(201, await Send(200));
        Assert.Equal(3, calls);
        Assert.Equal(200, await Send(200, tenant: "other"));
        Assert.Equal(200, await Send(200, user: "another"));
        Assert.Equal(200, await Send(200, path: "/another"));
        clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(202, await Send(202));
        Assert.Equal(7, calls);
        Assert.Equal(baseline + 4, await DB.Table("api_receipts").Count());
    });
}
