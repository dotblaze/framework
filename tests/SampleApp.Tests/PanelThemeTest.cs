using DotBlaze;
using DotBlaze.Panel;
using DotBlaze.Support.Colors;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;

namespace SampleApp.Tests;

[Collection("app")]
public class PanelThemeTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public void Presets_replace_each_other_without_changing_existing_customization()
    {
        var panel = DotBlaze.Panel.Panel.Make();
        Assert.Equal(PanelTheme.Default, panel.ThemeValue);
        Assert.Equal("default", panel.ThemeName);
        panel.Colors(new Dictionary<string, Palette> { ["primary"] = Color.Indigo })
            .Font("Inter").Theme("~/css/custom.css").Theme(PanelTheme.Noir).Theme(PanelTheme.Soft);
        Assert.Equal("soft", panel.ThemeName);
        Assert.Equal(Color.Indigo[500], panel.ColorPalettes["primary"][500]);
        Assert.Equal("Inter", panel.FontFamily);
        Assert.Equal(["~/css/custom.css"], panel.ThemeStylesheets);
        panel.Theme(PanelTheme.Default);
        Assert.Single(panel.ThemeStylesheets);
        Assert.Throws<ArgumentOutOfRangeException>(() => panel.Theme((PanelTheme)99));
        Assert.Throws<ArgumentException>(() => panel.Theme("javascript:alert(1)"));
    }

    [Theory]
    [InlineData(PanelTheme.Default)]
    [InlineData(PanelTheme.Noir)]
    [InlineData(PanelTheme.Sharp)]
    [InlineData(PanelTheme.Soft)]
    public async Task Presets_render_on_login_and_panel_and_assets_are_packaged(PanelTheme theme)
    {
        using var host = app.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            var panel = (DotBlaze.Panel.Panel)services.Single(s => s.ServiceType == typeof(PanelOptions)
                && ((PanelOptions)s.ImplementationInstance!).IdValue == "admin").ImplementationInstance!;
            panel.Theme(theme).Theme("~/css/custom.css");
        }));
        using var browser = host.CreateClient(new() { AllowAutoRedirect = false });
        var login = await browser.GetStringAsync("/admin/login");
        var email = $"theme-{theme}@example.test";
        Assert.Equal("/posts", (await browser.Submit("/register", "/register", BlogApp.Registration(email))).Location());
        var mail = host.Services.GetRequiredService<ArrayTransport>().Messages.Last();
        var verification = System.Text.RegularExpressions.Regex.Match(mail.TextBody ?? "", @"http://localhost(/verify-email/\S*)").Groups[1].Value;
        Assert.NotEmpty(verification);
        Assert.Equal("/posts?verified=1", (await browser.GetAsync(verification)).Location());
        var home = await browser.GetStringAsync("/admin");
        foreach (var html in new[] { login, home })
        {
            Assert.Contains($"data-fi-panel-theme=\"{theme.ToString().ToLowerInvariant()}\"", html);
            Assert.Contains("href=\"/css/custom.css\"", html);
            Assert.Equal(theme != PanelTheme.Default, html.Contains("/assets/themes.css?v="));
            if (theme != PanelTheme.Default)
                Assert.True(html.IndexOf("/assets/themes.css", StringComparison.Ordinal) < html.IndexOf("/css/custom.css", StringComparison.Ordinal));
        }
        using var guest = host.CreateClient(new() { AllowAutoRedirect = false });
        using var response = await guest.GetAsync("/admin/assets/themes.css");
        response.EnsureSuccessStatusCode();
        Assert.Equal("text/css", response.Content.Headers.ContentType?.MediaType);
        var css = await response.Content.ReadAsStringAsync();
        foreach (var name in new[] { "noir", "sharp", "soft" })
            Assert.Contains($":root.dark:where([data-fi-panel-theme=\"{name}\"])", css);
        Assert.DoesNotContain("[data-fi-theme=", css); // Reserved for the light/dark switcher's click handler.
    }

    [Fact]
    public async Task Generator_is_discovered_validates_names_and_preserves_existing_files()
    {
        var root = Directory.CreateTempSubdirectory("dotblaze-panel-theme-").FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "Blog.csproj"), "<Project><PropertyGroup><RootNamespace>Blog</RootNamespace></PropertyGroup></Project>");
            var services = new ServiceCollection();
            services.AddSingleton(new AppAssembly(typeof(PanelPackageProvider).Assembly));
            services.AddSingleton<IHostEnvironment>(new HostingEnvironment { ContentRootPath = root });
            using var provider = services.BuildServiceProvider();
            using var output = new StringWriter();
            Task<int> Run(params string[] args) => Commands.Run(provider, args, output, output);

            Assert.Equal(0, await Run("make:panel-theme", "--help"));
            foreach (var name in new[] { "../Unsafe", "/Unsafe", "C:\\Unsafe", "Theme.css" })
                Assert.Equal(1, await Run("make:panel-theme", name));
            Assert.False(Directory.Exists(Path.Combine(root, "wwwroot")));
            Assert.Equal(0, await Run("make:panel-theme", "Acme"));
            var path = Path.Combine(root, "wwwroot/css/panel/Acme.css");
            var css = await File.ReadAllTextAsync(path);
            Assert.Contains(":root.dark", css);
            Assert.Contains(".Theme(\"~/css/panel/Acme.css\")", output.ToString());
            await File.WriteAllTextAsync(path, "/* user changes */");
            Assert.Equal(1, await Run("make:panel-theme", "Acme"));
            Assert.Equal("/* user changes */", await File.ReadAllTextAsync(path));
            Assert.Equal(0, await Run("make:panel-theme", "Acme", "--force"));
            Assert.Equal(css, await File.ReadAllTextAsync(path));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
