namespace DotBlaze.Cli.Tests;

public class SailTest
{
    [Fact]
    public async Task Install_writes_the_files_and_keeps_settings_that_have_a_value()
    {
        using var app = new TempApp();
        File.WriteAllText(Path.Combine(app.Dir, ".env"), "DB_CONNECTION=sqlite\nDB_USERNAME=\nDB_PASSWORD=secret\n");
        var (code, output) = await app.Cli("sail:install", "--with=mysql,redis", "--devcontainer");
        Assert.Equal(0, code);
        Assert.Contains("dotnet add package DotBlaze.Database.MySql", output);
        Assert.Contains("dotnet add package DotBlaze.Redis", output);

        var compose = app.Read("compose.yaml");
        Assert.Contains("      DB_HOST: mysql\n", compose);
        Assert.Contains("\n  mysql:\n    image: mysql:", compose);
        Assert.Contains("      redis: { condition: service_healthy }\n", compose);
        Assert.EndsWith("  sail-mysql:\n  sail-redis:\n", compose);
        Assert.DoesNotContain("pgsql", compose);
        Assert.Contains("sdk:10.0", app.Read("docker/Dockerfile"));
        Assert.Equal("app", System.Text.Json.JsonDocument.Parse(app.Read(".devcontainer/devcontainer.json")).RootElement.GetProperty("service").GetString());
        var env = app.Read(".env").ReplaceLineEndings("\n");
        Assert.Contains("DB_CONNECTION=mysql\nDB_USERNAME=sail\nDB_PASSWORD=secret\n", env);
        Assert.Contains("DB_DATABASE=dotblaze\n", env);

        Assert.Equal(1, (await app.Cli("sail:install")).Code);
        Assert.Equal(compose, app.Read("compose.yaml"));
        app.Reference("src/DotBlaze.Database.Postgres/DotBlaze.Database.Postgres.csproj");
        (code, output) = await app.Cli("sail:install", "--with=pgsql", "--force");
        Assert.Equal(0, code);
        Assert.DoesNotContain("dotnet add package", output);
        Assert.Contains("DB_CONNECTION=pgsql", app.Read(".env"));
    }

    [Theory]
    [InlineData("--with=mongodb", "Unknown service 'mongodb'")]
    [InlineData("--with=pgsql,mysql", "Choose one database")]
    [InlineData("--wiht=pgsql", "Unknown argument")]
    public async Task Install_refuses_wrong_options(string option, string message)
    {
        using var app = new TempApp();
        var (code, output) = await app.Cli("sail:install", option);
        Assert.Equal(1, code);
        Assert.Contains(message, output);
        Assert.False(File.Exists(Path.Combine(app.Dir, "compose.yaml")));
    }

    [Theory]
    [InlineData("up -d", "compose up -d")]
    [InlineData("npm install", "compose exec -T app npm install")]
    [InlineData("redis ping", "compose exec -T redis redis-cli ping")]
    [InlineData("root-shell", "compose exec -u root -T app bash")]
    [InlineData("migrate --seed", "compose exec -T app dotnet run --no-launch-profile --project Shop.csproj -- migrate --seed")]
    public void Commands_go_to_the_right_container(string command, string docker)
    {
        var project = new AppProject(Path.Combine(Path.GetTempPath(), "Shop.csproj"), "Shop");
        Assert.Equal(docker, string.Join(' ', Sail.Arguments(project, command.Split(' '), terminal: false)!));
        Assert.DoesNotContain("-T", Sail.Arguments(project, command.Split(' '), terminal: true)!);
    }

    [Fact]
    public async Task Sail_needs_an_installation()
    {
        using var app = new TempApp();
        Assert.Contains("sail up", (await app.Cli("sail")).Output);
        var (code, output) = await app.Cli("sail", "ps");
        Assert.Equal(1, code);
        Assert.Contains("sail:install", output);
    }
}
