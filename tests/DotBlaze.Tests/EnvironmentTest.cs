using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;

namespace DotBlaze.Tests;

[CollectionDefinition("environment", DisableParallelization = true)]
public sealed class EnvironmentCollection;

[Collection("environment")]
public class EnvironmentTest
{
    [Theory]
    [InlineData("local", "Development")]
    [InlineData("development", "Development")]
    [InlineData("production", "Production")]
    [InlineData("staging", "Staging")]
    [InlineData("testing", "Testing")]
    [InlineData("Preview", "Preview")]
    public void Dotenv_selects_environment_before_host_configuration_loads(string value, string expected)
    {
        WithEnvironment(root =>
        {
            File.WriteAllText(Path.Combine(root, ".env"), $"APP_ENV={value}\n");
            File.WriteAllText(Path.Combine(root, $"appsettings.{expected}.json"), "{\"environment_marker\":\"loaded\"}");
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", "Other");
            var builder = WebApplication.CreateBuilder(Application.Bootstrap(["--contentRoot", root]));
            Assert.Equal(expected, builder.Environment.EnvironmentName);
            Assert.Equal("loaded", builder.Configuration["environment_marker"]);
            using var app = builder.Build();
        });
    }

    [Fact]
    public void Process_app_env_wins_and_missing_app_env_preserves_dotnet_fallback()
    {
        WithEnvironment(root =>
        {
            File.WriteAllText(Path.Combine(root, ".env"), "APP_ENV=local\n");
            Environment.SetEnvironmentVariable("APP_ENV", "production");
            Assert.Equal("Production", Application.Bootstrap(["--contentRoot", root]).EnvironmentName);
            File.Delete(Path.Combine(root, ".env"));
            Environment.SetEnvironmentVariable("APP_ENV", null);
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", "Staging");
            var builder = WebApplication.CreateBuilder(Application.Bootstrap(["--contentRoot", root]));
            Assert.Equal(Environments.Staging, builder.Environment.EnvironmentName);
            using var app = builder.Build();
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", null);
            var defaults = WebApplication.CreateBuilder(Application.Bootstrap(["--contentRoot", root]));
            Assert.Equal(Environments.Production, defaults.Environment.EnvironmentName);
            using var defaultApp = defaults.Build();
        });
    }

    static void WithEnvironment(Action<string> test)
    {
        string[] names = ["APP_ENV", "DOTNET_ENVIRONMENT", "ASPNETCORE_ENVIRONMENT"];
        var previous = names.ToDictionary(n => n, Environment.GetEnvironmentVariable);
        var root = Directory.CreateTempSubdirectory("dotblaze-env-").FullName;
        try
        {
            foreach (var name in names) Environment.SetEnvironmentVariable(name, null);
            test(root);
        }
        finally
        {
            foreach (var (name, value) in previous) Environment.SetEnvironmentVariable(name, value);
            Directory.Delete(root, recursive: true);
        }
    }
}
