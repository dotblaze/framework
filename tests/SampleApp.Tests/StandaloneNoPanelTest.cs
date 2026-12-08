using DotBlaze;
using DotBlaze.Panel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace SampleApp.Tests;

public class NoPanelApp : BlogApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<PanelOptions>();
            services.RemoveAll<PanelRuntime>();
            services.RemoveAll<PanelContext>();
        });
    }
}

[Collection("app")]
public class StandaloneNoPanelTest(NoPanelApp app) : IClassFixture<NoPanelApp>
{
    [Fact]
    public async Task Standalone_components_and_assets_do_not_require_a_registered_panel()
    {
        Assert.Empty(app.Services.GetServices<PanelOptions>());
        using var browser = await app.SignUp("no-panel@example.test");
        var page = await browser.GetAsync("/components");
        Assert.True(page.IsSuccessStatusCode, await page.Content.ReadAsStringAsync());
        Assert.Contains("Standalone components", await page.Content.ReadAsStringAsync());
        var live = await LiveDriver.Find(browser, "/components", "standalone-components");
        Assert.True((await live.Call("$components_mount", "clear-note")).IsSuccessStatusCode);
        Assert.True((await live.Call("$components_cancel")).IsSuccessStatusCode);
        Assert.True((await browser.GetAsync("/_components/components.css")).IsSuccessStatusCode);
        Assert.True((await browser.GetAsync("/_components/components.js")).IsSuccessStatusCode);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await browser.GetAsync("/_components/unknown.js")).StatusCode);
    }
}
