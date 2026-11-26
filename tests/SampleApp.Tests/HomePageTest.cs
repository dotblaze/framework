using Microsoft.AspNetCore.Mvc.Testing;

namespace SampleApp.Tests;

public class HomePageTest(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Home_renders_view_from_resources_with_config_value()
    {
        var html = await factory.CreateClient().GetStringAsync("/");

        Assert.Contains("Selamat datang di SampleApp", html);   // view + config/app.json
        Assert.Contains("<title>SampleApp</title>", html);      // layout resources/views/layouts/app
    }
}
