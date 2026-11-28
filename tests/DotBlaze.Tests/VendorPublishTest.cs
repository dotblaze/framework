using Courier;
using DotBlaze.ArtificialIntelligence;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;

namespace DotBlaze.Tests;

public sealed class VendorPublishTest : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("dotblaze-publish-").FullName;

    ServiceProvider Services(params PublishableResource[] extra)
    {
        File.WriteAllText(Path.Combine(root, "Shop.csproj"), "<Project><PropertyGroup><RootNamespace>Acme.Shop</RootNamespace></PropertyGroup></Project>");
        var config = new ConfigurationManager();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { ContentRootPath = root, ApplicationName = "DotBlaze.Tests" });
        services.AddLogging();
        Application.AddCore(services, config, typeof(TestApp).Assembly, root);
        new CourierServiceProvider().Register(services, config);
        new AiServiceProvider().Register(services, config);
        foreach (var resource in extra) services.AddSingleton(resource);
        return services.BuildServiceProvider();
    }

    static async Task<(int Code, string Output)> Run(IServiceProvider services, params string[] options)
    {
        using var output = new StringWriter();
        var code = await Commands.Run(services, ["vendor:publish", .. options], output, output);
        return (code, output.ToString());
    }

    [Fact]
    public async Task Lists_resources_then_filters_by_provider_package_and_tag_without_overwriting()
    {
        using var services = Services();
        var listed = await Run(services);
        Assert.Equal(0, listed.Code);
        Assert.Contains("Courier.CourierServiceProvider", listed.Output);
        Assert.Contains("ai-config", listed.Output);
        Assert.False(Directory.Exists(Path.Combine(root, "config")));
        Assert.Equal(0, (await Run(services, "--provider=Courier.CourierServiceProvider", "--tag=courier-config")).Code);
        var path = Path.Combine(root, "config", "Courier.cs");
        var original = File.ReadAllText(path);
        Assert.Contains("namespace Acme.Shop.Configuration;", original);
        Assert.False(Directory.Exists(Path.Combine(root, "lang")));
        File.WriteAllText(path, "custom");
        Assert.Contains("Skipped:", (await Run(services, "--tag=courier-config")).Output);
        Assert.Equal("custom", File.ReadAllText(path));
        Assert.Equal(0, (await Run(services, "--package=DotBlaze.TestPackage", "--tag=courier-config", "--force")).Code);
        Assert.Equal(original, File.ReadAllText(path));
        Assert.Equal(1, (await Run(services, "--tag=missing")).Code);
        Assert.Equal(1, (await Run(services, "--provider=Missing.Provider")).Code);
        Assert.Equal(1, (await Run(services, "--package=DotBlaze.AI", "--tag=courier-config")).Code);
        Assert.Equal(1, (await Run(services, "--all", "--tag=config")).Code);
    }

    [Fact]
    public async Task All_copies_raw_resources_and_publishes_compilable_configuration()
    {
        using var services = Services();
        var result = await Run(services, "--all");
        Assert.True(result.Code == 0, result.Output);
        var package = typeof(CourierServiceProvider).Assembly;
        using var source = package.GetManifestResourceStream(package.GetManifestResourceNames().Single(n => n.Replace('\\', '/') == "lang/en/messages.json"))!;
        using var bytes = new MemoryStream();
        await source.CopyToAsync(bytes);
        Assert.Equal(bytes.ToArray(), File.ReadAllBytes(Path.Combine(root, "lang/vendor/courier/en/messages.json")));
        var files = Directory.GetFiles(Path.Combine(root, "config"), "*.cs");
        Assert.Equal(2, files.Length);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(ConfigFile).Assembly.Location).Distinct().Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("PublishedConfig", files.Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f))), references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var assembly = new MemoryStream();
        var emitted = compilation.Emit(assembly);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics));
        var loaded = System.Reflection.Assembly.Load(assembly.ToArray());
        var values = ConfigLoader.Load(loaded, services.GetRequiredService<IHostEnvironment>());
        Assert.Equal("openai", values["ai:default"]);
        Assert.Equal("mail", values["courier:channel"]);
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("/outside.txt")]
    [InlineData("C:\\outside.txt")]
    [InlineData("config/../../outside.txt")]
    [InlineData("config/file:stream")]
    [InlineData("config./File.cs")]
    [InlineData("config /File.cs")]
    public async Task Refuses_unsafe_paths_before_any_files_are_written(string destination)
    {
        using var services = Services(new PublishableResource(typeof(CourierServiceProvider), "lang/en/messages.json", destination, ["unsafe"]));
        Assert.Equal(1, (await Run(services, "--all")).Code);
        Assert.False(Directory.Exists(Path.Combine(root, "config")));
    }

    [Fact]
    public async Task Refuses_missing_sources_and_destination_collisions_before_writing()
    {
        using (var services = Services(new PublishableResource(typeof(CourierServiceProvider), "missing", "config/Missing.cs", ["broken"])))
            Assert.Equal(1, (await Run(services, "--all")).Code);
        Assert.False(Directory.Exists(Path.Combine(root, "config")));
        using (var services = Services(new PublishableResource(typeof(CourierServiceProvider), "lang/en/messages.json", "config/Courier.cs", ["collision"])))
            Assert.Contains("Multiple resources", (await Run(services, "--all", "--force")).Output);
        Assert.False(Directory.Exists(Path.Combine(root, "config")));
    }

    [Fact]
    public async Task Refuses_symbolic_links_even_with_force()
    {
        using var services = Services();
        var outside = Directory.CreateTempSubdirectory("dotblaze-publish-outside-").FullName;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var start = new System.Diagnostics.ProcessStartInfo("cmd.exe") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                start.Arguments = $"/c mklink /J \"{Path.Combine(root, "config")}\" \"{outside}\"";
                using var process = System.Diagnostics.Process.Start(start)!;
                await process.WaitForExitAsync();
                Assert.Equal(0, process.ExitCode);
            }
            else Directory.CreateSymbolicLink(Path.Combine(root, "config"), outside);
            var result = await Run(services, "--tag=config", "--force");
            Assert.Equal(1, result.Code);
            Assert.Contains("symbolic link", result.Output);
            Assert.Empty(Directory.GetFiles(outside));
        }
        finally
        {
            if (Directory.Exists(Path.Combine(root, "config"))) Directory.Delete(Path.Combine(root, "config"));
            Directory.Delete(outside);
        }
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
