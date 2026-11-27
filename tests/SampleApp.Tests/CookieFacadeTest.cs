using DotBlaze;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace SampleApp.Tests;

public sealed class CookieBlogApp : BlogApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, CookieEndpoints>());
    }

    sealed class CookieEndpoints : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.UseWhen(c => c.Request.Path == "/_test/cookies", branch =>
                branch.Run(context => ServiceScope.Run(context.RequestServices, async () =>
                {
                    if (context.Request.Query.ContainsKey("write"))
                    {
                        Cookie.Put("immediate", "yes");
                        Cookie.Queue("theme", "light");
                        Cookie.Queue("theme", "dark");
                        Cookie.Queue("note", "hello world");
                        Cookie.QueueForget("obsolete");
                        DotBlaze.Context.Add("visitor", "first");
                    }
                    await context.Response.WriteAsJsonAsync(new
                    {
                        theme = Cookie.Get("theme", "none"),
                        has = Cookie.Has("theme"),
                        note = Cookie.Get("note"),
                        visitor = DotBlaze.Context.Get("visitor", "none"),
                    });
                })));
            next(app);
        };
    }
}

[Collection("app")]
public class CookieFacadeTest(CookieBlogApp app) : IClassFixture<CookieBlogApp>
{
    [Fact]
    public async Task Cookies_flush_before_response_and_context_is_request_scoped()
    {
        using var browser = app.Browser();
        var response = await browser.GetAsync("/_test/cookies?write=1");
        response.EnsureSuccessStatusCode();
        var headers = response.Headers.GetValues("Set-Cookie").ToArray();
        Assert.Single(headers, h => h.StartsWith("theme=dark"));
        Assert.DoesNotContain(headers, h => h.StartsWith("theme=light"));
        Assert.Contains(headers, h => h.StartsWith("immediate=yes") && h.Contains("httponly") && h.Contains("samesite=lax"));
        Assert.Contains(headers, h => h.StartsWith("obsolete=") && h.Contains("expires="));
        Assert.Contains("\"visitor\":\"first\"", await response.Content.ReadAsStringAsync());
        var subsequent = await browser.GetStringAsync("/_test/cookies");
        Assert.Contains("\"theme\":\"dark\"", subsequent);
        Assert.Contains("\"visitor\":\"none\"", subsequent);
        Assert.Contains("\"has\":true", subsequent);
        Assert.Contains("\"note\":\"hello world\"", subsequent);
    }
}

public sealed class DevelopmentBlogApp : BlogApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseEnvironment("Development").UseDefaultServiceProvider(options =>
        {
            options.ValidateScopes = true;
            options.ValidateOnBuild = true;
        });
    }
}

[Collection("app")]
public class DevelopmentStartupTest(DevelopmentBlogApp app) : IClassFixture<DevelopmentBlogApp>
{
    [Fact]
    public async Task Development_boot_uses_a_real_scope()
    {
        using var browser = app.Browser();
        (await browser.GetAsync("/")).EnsureSuccessStatusCode();
    }
}
