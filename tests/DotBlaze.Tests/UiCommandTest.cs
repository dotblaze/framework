using DotBlaze.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;

namespace DotBlaze.Tests;

public sealed class UiCommandTest : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("dotblaze-ui-test-").FullName;

    async Task<(int Code, string Output)> Run(params string[] args)
    {
        var config = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { ContentRootPath = root });
        services.AddSingleton(new AppAssembly(typeof(UiProvider).Assembly));
        new UiProvider().Register(services, config);
        using var provider = services.BuildServiceProvider();
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = await Commands.Call(provider, args, output, error, CancellationToken.None);
        return (code, output.ToString() + error.ToString());
    }

    [Fact]
    public async Task Install_is_idempotent_and_preserves_css_and_customized_components()
    {
        Directory.CreateDirectory(Path.Combine(root, "resources/css"));
        var path = Path.Combine(root, "resources/css/app.css");
        await File.WriteAllTextAsync(path, "@import 'tailwindcss';\n:root { --custom: purple; }\n");
        Assert.Equal(0, (await Run("ui", "component", "install")).Code);
        var css = await File.ReadAllTextAsync(path);
        Assert.True(css.IndexOf("tailwindcss") < css.IndexOf("./ui.css"));
        Assert.Contains("--custom: purple", css);
        Assert.Equal(0, (await Run("ui", "component", "install")).Code);
        Assert.Equal(css, await File.ReadAllTextAsync(path));
        foreach (var name in new[] { "avatar", "button", "field", "input", "textarea", "select", "checkbox", "accordion", "badge", "breadcrumbs", "callout", "card", "heading", "progress", "radio", "separator", "skeleton", "slider", "switch", "text", "toggle" })
            Assert.Equal(0, (await Run("ui", "component", "add", name)).Code);
        Assert.True(File.Exists(Path.Combine(root, "wwwroot/js/ui.bundle.js")));
        var combobox = await Run("ui", "component", "add", "combobox");
        Assert.Equal(0, combobox.Code);
        Assert.DoesNotContain("<script", combobox.Output);
        Assert.Contains("data-ui-combobox", await File.ReadAllTextAsync(Path.Combine(root, "resources/views/components/ui/combobox.blade.html")));
        Assert.Contains("window.DotBlazeCombobox", await File.ReadAllTextAsync(Path.Combine(root, "wwwroot/js/ui.bundle.js")));
        var catalog = (await Run("ui", "component", "list")).Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToArray();
        Assert.Equal(54, catalog.Length);
        foreach (var component in catalog)
        {
            Assert.Equal(0, (await Run("ui", "component", "add", component)).Code);
            Assert.True(File.Exists(Path.Combine(root, $"resources/views/components/ui/{component}.blade.html")));
        }
        Assert.Contains("DotBlazeUI", await File.ReadAllTextAsync(Path.Combine(root, "wwwroot/js/ui.bundle.js")));
        Assert.Equal(0, (await Run("ui", "component", "add", "modal")).Code);
        Assert.False(Directory.Exists(Path.Combine(root, "wwwroot/vendor")));
        Assert.Equal(0, (await Run("ui", "component", "add", "editor")).Code);
        var avatar = Path.Combine(root, "resources/views/components/ui/avatar.blade.html");
        Assert.Contains("ui-avatar", await File.ReadAllTextAsync(avatar));
        await File.WriteAllTextAsync(avatar, "my custom avatar");
        await File.WriteAllTextAsync(Path.Combine(root, "resources/css/ui.css"), "my theme");
        await Run("ui", "component", "install");
        Assert.Contains("Skipped", (await Run("ui", "component", "add", "avatar")).Output);
        Assert.Equal("my custom avatar", await File.ReadAllTextAsync(avatar));
        Assert.Equal("my theme", await File.ReadAllTextAsync(Path.Combine(root, "resources/css/ui.css")));
    }

    [Fact]
    public async Task Install_provides_all_assets_without_copying_components()
    {
        Assert.Equal(0, (await Run("ui", "component", "install")).Code);
        Assert.False(Directory.Exists(Path.Combine(root, "resources/views")));
        foreach (var asset in new[] { "js/ui.bundle.js", "js/ui.esm.js", "css/ui.widgets.css" })
            Assert.True(File.Exists(Path.Combine(root, "wwwroot", asset)));
    }

    [Fact]
    public async Task Add_only_copies_an_override_without_requiring_install()
    {
        Assert.Equal(0, (await Run("ui", "component", "add", "button")).Code);
        Assert.True(File.Exists(Path.Combine(root, "resources/views/components/ui/button.blade.html")));
        Assert.False(Directory.Exists(Path.Combine(root, "wwwroot")));
        Assert.False(Directory.Exists(Path.Combine(root, "resources/css")));
    }

    [Fact]
    public async Task Help_and_list_are_read_only_and_invalid_input_does_not_publish()
    {
        Assert.Contains("ui component install", (await Run("ui")).Output);
        Assert.Contains("ui component add <name>", (await Run("ui", "component")).Output);
        Assert.Equal(1, (await Run("ui", "component", "add")).Code);
        Assert.Equal(1, (await Run("ui", "component", "list", "unexpected")).Code);
        Assert.Equal(1, (await Run("ui", "component", "unknown")).Code);
        Assert.Contains("avatar", (await Run("ui", "component", "list")).Output);
        Assert.Equal(1, (await Run("ui", "component", "add", "../../escape")).Code);
        Assert.Equal(1, (await Run("ui", "component", "install", "unexpected")).Code);
        Assert.Equal(1, (await Run("ui", "unknown")).Code);
        Assert.Empty(Directory.GetFileSystemEntries(root));
        Assert.Contains("ui", (await Run("list")).Output);
    }

    [Theory]
    [InlineData("install")]
    [InlineData("list")]
    [InlineData("add", "avatar")]
    [InlineData("layout")]
    [InlineData("theme")]
    public async Task Legacy_commands_and_incomplete_groups_are_rejected(params string[] args)
    {
        var result = await Run(["ui", .. args]);
        Assert.Equal(1, result.Code);
        Assert.Contains("dotblaze ui component", result.Output);
        Assert.Empty(Directory.GetFileSystemEntries(root));
    }

    [Theory]
    [InlineData("/* @import './ui.css'; */\n", false)]
    [InlineData("@import url('./ui.css');\n", true)]
    [InlineData("@charset \"UTF-8\";\n", false)]
    public async Task Import_handling_preserves_comments_charset_and_existing_imports(string original, bool exists)
    {
        Directory.CreateDirectory(Path.Combine(root, "resources/css"));
        var path = Path.Combine(root, "resources/css/app.css");
        await File.WriteAllTextAsync(path, original);
        Assert.Equal(0, (await Run("ui", "component", "install")).Code);
        var css = await File.ReadAllTextAsync(path);
        if (exists) Assert.Equal(original, css);
        else Assert.Contains("@import \"./ui.css\";", css);
        if (original.StartsWith("@charset")) Assert.StartsWith("@charset", css);
    }

    [Fact]
    public async Task Symlinked_css_is_rejected_without_modifying_the_target()
    {
        var outside = Path.Combine(root, "outside.css");
        await File.WriteAllTextAsync(outside, "untouched");
        Directory.CreateDirectory(Path.Combine(root, "resources/css"));
        var link = Path.Combine(root, "resources/css/app.css");
        try { File.CreateSymbolicLink(link, outside); }
        catch (UnauthorizedAccessException) { return; } // Windows without symlink privilege.
        catch (IOException e) when (OperatingSystem.IsWindows() && (e.HResult & 0xffff) == 1314) { return; }
        try
        {
            Assert.Equal(1, (await Run("ui", "component", "install")).Code);
            Assert.Equal("untouched", await File.ReadAllTextAsync(outside));
            Assert.False(File.Exists(Path.Combine(root, "resources/css/ui.css")));
        }
        finally { File.Delete(link); }
    }

    [Theory]
    [InlineData("layout", "shell", "resources/views/layouts/shell.blade.html")]
    [InlineData("layout", "sidebar", "resources/views/layouts/sidebar.blade.html")]
    [InlineData("layout", "centered", "resources/views/layouts/centered.blade.html")]
    [InlineData("theme", "indigo", "resources/css/indigo.css")]
    [InlineData("theme", "slate", "resources/css/slate.css")]
    [InlineData("theme", "teal", "resources/css/teal.css")]
    public async Task Catalog_preview_conflicts_and_explicit_overwrite(string group, string entry, string path)
    {
        Assert.Contains(entry, (await Run("ui", group, "list")).Output);
        Assert.Equal(0, (await Run("ui", group, "add", entry, "--dry-run")).Code);
        Assert.Empty(Directory.GetFileSystemEntries(root));
        Assert.Equal(0, (await Run("ui", group, "add", entry)).Code);
        var file = Path.Combine(root, path);
        var original = await File.ReadAllTextAsync(file);
        if (group == "theme") Assert.Contains("--ui-accent:", original);
        await File.WriteAllTextAsync(file, "edited");
        Assert.Equal(1, (await Run("ui", group, "add", entry)).Code);
        Assert.Equal("edited", await File.ReadAllTextAsync(file));
        Assert.Equal(0, (await Run("ui", group, "add", entry, "--force")).Code);
        Assert.Equal(original, await File.ReadAllTextAsync(file));
        if (group == "theme") Assert.Equal(2, File.ReadAllText(Path.Combine(root, "resources/css/app.css")).Split(entry + ".css").Length);
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
