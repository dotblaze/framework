using DotBlaze.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;

namespace DotBlaze.Tests;

public sealed class McpGeneratorTest : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("dotblaze-mcp-generator-").FullName;

    public McpGeneratorTest() => File.WriteAllText(Path.Combine(root, "App.csproj"), "<Project><PropertyGroup><RootNamespace>Example</RootNamespace></PropertyGroup></Project>");

    async Task<int> Run(params string[] args)
    {
        var services = new ServiceCollection();
        services.AddSingleton(new AppAssembly(typeof(McpServiceProvider).Assembly));
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { ContentRootPath = root });
        await using var provider = services.BuildServiceProvider();
        return await Commands.Run(provider, args, TextWriter.Null, TextWriter.Null);
    }

    [Theory]
    [InlineData("server", "Servers")]
    [InlineData("tool", "Tools")]
    [InlineData("resource", "Resources")]
    [InlineData("prompt", "Prompts")]
    [InlineData("app-resource", "Resources")]
    [InlineData("app", "Apps")]
    [InlineData("skill", "Skills")]
    public async Task Generators_are_discovered_namespaced_and_preserve_existing_files(string kind, string folder)
    {
        Assert.Equal(0, await Run("make:mcp-" + kind, "Nested/Example"));
        var path = Path.Combine(root, "app", "Mcp", folder, "Nested", "Example.cs");
        Assert.Contains($"namespace Example.Mcp.{folder}.Nested;", File.ReadAllText(path));
        if (kind == "app")
        {
            Assert.Contains("McpAppUi(ResourceUri = AppUri)", File.ReadAllText(path));
            Assert.Contains("UriTemplate = AppUri", File.ReadAllText(path));
        }
        File.WriteAllText(path, "custom");
        Assert.Equal(1, await Run("make:mcp-" + kind, "Nested/Example"));
        Assert.Equal("custom", File.ReadAllText(path));
        Assert.Equal(0, await Run("make:mcp-" + kind, "Nested/Example", "--force"));
    }

    async Task<(int Code, string Output)> Inspector(params string[] args)
    {
        var services = new ServiceCollection();
        services.AddSingleton(new AppAssembly(typeof(McpServiceProvider).Assembly));
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { ContentRootPath = root });
        new McpServiceProvider().Register(services, new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        await using var provider = services.BuildServiceProvider();
        await ServiceScope.Use(provider, () =>
        {
            DotBlaze.Mcp.Mcp.Local<McpTest.MemberServer>("member");
            return Task.CompletedTask;
        });
        var output = new StringWriter();
        var code = await Commands.Run(provider, ["mcp:inspector", "member", .. args], output, output);
        return (code, output.ToString());
    }

    [Fact]
    public async Task Inspector_only_launches_an_installed_local_package_on_request()
    {
        var preview = await Inspector();
        Assert.Equal(0, preview.Code);
        Assert.Contains("mcp:start member", preview.Output);
        var missing = await Inspector("--launch");
        Assert.Equal(1, missing.Code);
        Assert.Contains("Install @modelcontextprotocol/inspector", missing.Output);
    }

    [IntegrationFact("DBZ_TEST_NODE")]
    public async Task Inspector_passes_stdio_arguments_to_a_local_node_entry_point()
    {
        var package = Directory.CreateDirectory(Path.Combine(root, "node_modules/@modelcontextprotocol/inspector"));
        File.WriteAllText(Path.Combine(package.FullName, "package.json"), """{"bin":{"mcp-inspector":"entry.cjs"}}""");
        File.WriteAllText(Path.Combine(package.FullName, "entry.cjs"),
            """require("fs").writeFileSync("args.json", JSON.stringify(process.argv.slice(2)));""");
        Assert.Equal(0, (await Inspector("--launch")).Code);
        Assert.Equal(["dotnet", "run", "--no-build", "--no-launch-profile", "--", "mcp:start", "member"],
            System.Text.Json.JsonSerializer.Deserialize<string[]>(File.ReadAllText(Path.Combine(root, "args.json")))!);
    }

    [Fact]
    public async Task Generator_rejects_traversal()
    {
        Assert.Equal(1, await Run("make:mcp-tool", "../Escape"));
        Assert.False(Directory.Exists(Path.Combine(root, "app")));
    }

    public void Dispose() => Directory.Delete(root, true);
}
