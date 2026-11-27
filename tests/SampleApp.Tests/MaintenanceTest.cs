using DotBlaze;
using SampleApp.Models;

namespace SampleApp.Tests;

/// <summary>Maintenance mode in the cache (so the test leaves no file behind in the sample's folder).</summary>
public sealed class MaintenanceBlogApp : BlogApp
{
    protected override void Settings(IDictionary<string, string?> settings)
    {
        base.Settings(settings);
        settings["app:maintenance:driver"] = "cache";
    }
}

[Collection("app")]
public class MaintenanceTest(MaintenanceBlogApp app) : IClassFixture<MaintenanceBlogApp>
{
    [Fact]
    public async Task Bypass_tokens_expire_with_the_application_clock()
    {
        using var clock = Date.Freeze(DateTimeOffset.Parse("2030-01-01T00:00:00Z"));
        await app.Run(() => Maintenance.Down(new MaintenanceOptions { Secret = "clock-bypass" }));
        try
        {
            var browser = app.Client();
            (await browser.Get("/clock-bypass")).AssertRedirect("/");
            (await browser.Get("/")).AssertOk();
            clock.Advance(TimeSpan.FromHours(13));
            (await browser.Get("/")).AssertStatus(503);
        }
        finally { await app.Run(() => Maintenance.Up()); }
    }

    [Fact]
    public async Task Down_answers_503_until_up_with_a_secret_bypass_and_exceptions()
    {
        await app.Run(() => Maintenance.Down(new MaintenanceOptions { Secret = "let-me-in", Retry = 60 }));
        try
        {
            var guest = app.Client();
            (await guest.Get("/")).AssertStatus(503).AssertHeader("Retry-After", "60").AssertSeeText("Service Unavailable");
            (await guest.GetJson("/api/posts")).AssertStatus(503).AssertJson(new { message = "Service Unavailable" });

            var admin = app.Client();
            (await admin.Get("/let-me-in")).AssertRedirect("/").AssertCookie(".dotblaze.maintenance");
            (await admin.Get("/")).AssertOk();
            (await guest.Get("/")).AssertStatus(503);

            Maintenance.Except("/api/*");
            (await guest.GetJson("/api/posts")).AssertOk();
        }
        finally { await app.Run(() => Maintenance.Up()); }

        (await app.Client().Get("/")).AssertOk();
        Assert.False(await app.Run(() => Maintenance.Active()));
    }

    [Fact]
    public async Task Cache_headers_and_etags()
    {
        var post = await app.Run(async () => await Post.Factory().For(await User.Factory().Create()).Create());
        var first = (await app.Client().GetJson($"/api/posts/{post.Id}")).AssertOk().AssertHeader("Cache-Control", "public, max-age=60");
        var etag = first.Response.Headers.ETag!.Tag;

        (await app.Client().WithHeader("If-None-Match", etag).GetJson($"/api/posts/{post.Id}")).AssertStatus(304);
        (await app.Client().WithHeader("If-None-Match", "\"other\"").GetJson($"/api/posts/{post.Id}")).AssertOk().AssertJsonPath("id", post.Id);
    }
}
