using DotBlaze.ArtificialIntelligence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;

namespace DotBlaze.Tests;

public sealed class PackageGeneratorTest : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("dotblaze-generator-").FullName;

    async Task<(int Code, string Output)> Run(params string[] args)
    {
        var services = new ServiceCollection();
        services.AddSingleton(new AppAssembly(typeof(AiServiceProvider).Assembly));
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { ContentRootPath = root });
        using var provider = services.BuildServiceProvider();
        using var output = new StringWriter();
        var code = await Commands.Run(provider, args, output, output);
        return (code, output.ToString());
    }

    public PackageGeneratorTest() => File.WriteAllText(Path.Combine(root, "Blog.csproj"),
        "<Project><PropertyGroup><RootNamespace>Acme.Blog</RootNamespace></PropertyGroup></Project>");

    [Fact]
    public async Task Package_owns_all_ai_commands_and_preserves_templates_and_force()
    {
        var commands = Commands.Discover(new AppAssembly(typeof(AiServiceProvider).Assembly));
        foreach (var name in new[] { "make:agent", "make:agent-middleware", "make:tool" })
        {
            Assert.Equal(typeof(AiServiceProvider).Assembly, commands[name].Type.Assembly);
            Assert.Contains(name, (await Run("list")).Output);
            Assert.Contains("Usage:", (await Run(name, "--help")).Output);
        }
        Assert.Equal(0, (await Run("make:agent", "Sales/Coach", "--structured")).Code);
        var path = Path.Combine(root, "app/Ai/Agents/Sales/Coach.cs");
        var structured = File.ReadAllText(path);
        Assert.Contains("namespace Acme.Blog.Ai.Agents.Sales;", structured);
        Assert.Contains("Structured<Result>", structured);
        Assert.Equal(1, (await Run("make:agent", "Sales/Coach")).Code);
        Assert.Equal(structured, File.ReadAllText(path));
        Assert.Equal(0, (await Run("make:agent", "Sales/Coach", "-f")).Code);
        Assert.DoesNotContain("Structured<Result>", File.ReadAllText(path));
        Assert.Equal(0, (await Run("make:agent-middleware", "LogPrompts")).Code);
        Assert.Contains("DelegatingChatClient(inner)", File.ReadAllText(Path.Combine(root, "app/Ai/Middleware/LogPrompts.cs")));
        Assert.Equal(0, (await Run("make:tool", "WeatherTool")).Code);
        Assert.Contains("[Description(", File.ReadAllText(Path.Combine(root, "app/Ai/Tools/WeatherTool.cs")));
    }

    [Theory]
    [InlineData("../Unsafe")]
    [InlineData("/Unsafe")]
    [InlineData("C:\\Unsafe")]
    [InlineData("Folder//Unsafe")]
    [InlineData("Unsafe.cs")]
    public async Task Rejects_unsafe_class_names_without_creating_files(string name)
    {
        Assert.Equal(1, (await Run("make:tool", name)).Code);
        Assert.False(Directory.Exists(Path.Combine(root, "app")));
    }

    [Fact]
    public async Task Missing_arguments_and_unknown_options_fail_without_writing()
    {
        Assert.Equal(1, (await Run("make:agent")).Code);
        Assert.Equal(1, (await Run("make:agent", "Assistant", "--strctured")).Code);
        Assert.False(Directory.Exists(Path.Combine(root, "app")));
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
