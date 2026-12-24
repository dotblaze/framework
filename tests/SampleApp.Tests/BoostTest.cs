using System.Net;
using System.Text;
using System.Text.Json;
using DotBlaze;
using DotBlaze.Boost;
using DotBlaze.Mcp.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using SampleApp.Models;

namespace SampleApp.Tests;

/// <summary>Boost only works in Development.</summary>
public sealed class BoostApp : BlogApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseEnvironment("Development");
    }

    public Task Mcp(Func<TestServer, Task> test) => Run(async () =>
    {
        await using var server = await TestServer.Create<BoostServer>(Services);
        await test(server);
    });
}

[Collection("app")]
public class BoostTest(BoostApp app) : IClassFixture<BoostApp>
{
    static async Task<string> Call(TestServer server, string tool, object? arguments = null)
    {
        var result = (await server.Call(tool, arguments is null ? null : JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(arguments)))).Result;
        var text = ((TextContentBlock)result.Content.Single()).Text;
        Assert.False(result.IsError == true, text);
        return text;
    }

    static async Task<string> Fail(TestServer server, string tool, object arguments) =>
        ((TextContentBlock)(await server.Call(tool, JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(arguments)))).AssertError().Result.Content.Single()).Text;

    [Fact]
    public Task Application_routes_and_urls() => app.Mcp(async server =>
    {
        var info = await Call(server, "application-info");
        Assert.Contains("SampleApp.Models.Post", info);
        Assert.Contains("\"DotBlaze.Panel\":", info);
        Assert.Contains("/login", await Call(server, "list-routes", new { filter = "login" }));
        Assert.DoesNotContain("/posts", await Call(server, "list-routes", new { filter = "login" }));
        Assert.Equal("http://localhost/posts", await Call(server, "get-absolute-url", new { path = "posts" }));
        Assert.EndsWith("/login", await Call(server, "get-absolute-url", new { route = "login" }));
        await Fail(server, "get-absolute-url", new { route = "no.such.route" });
    });

    [Fact]
    public Task Schema_and_queries() => app.Mcp(async server =>
    {
        var user = await User.Factory().Create(new { Email = "boost@example.com" });
        var driver = Environment.GetEnvironmentVariable("DOTBLAZE_TEST_DB") ?? "sqlite";
        Assert.Contains($"\"default\":\"{driver}\"", await Call(server, "database-connections"));

        var names = JsonDocument.Parse(await Call(server, "database-schema")).RootElement;
        Assert.Contains("posts", names.GetProperty("tables").EnumerateArray().Select(t => t.GetString()!.ToLowerInvariant()));
        var post = JsonDocument.Parse(await Call(server, "database-schema", new { filter = "posts" })).RootElement.GetProperty("tables").EnumerateArray()
            .Single(t => t.GetProperty("name").GetString()!.ToLowerInvariant() == "posts");
        var columns = post.GetProperty("columns").EnumerateArray().Select(c => c.GetProperty("name").GetString()!.ToLowerInvariant()).ToList();
        Assert.Contains("title", columns);
        Assert.Contains("user_id", columns);
        Assert.Equal("id", post.GetProperty("primaryKey").EnumerateArray().Single().GetString()!.ToLowerInvariant());
        Assert.Contains("users(id)", post.GetProperty("foreignKeys").ToString().ToLowerInvariant());

        var quoted = driver switch { "mysql" => "`users`", "sqlsrv" => "[users]", _ => "\"users\"" };
        var rows = JsonDocument.Parse(await Call(server, "database-query", new { query = $"SELECT * FROM {quoted};" })).RootElement;
        Assert.Contains("boost@example.com", rows.GetProperty("rows").ToString());
        Assert.False(rows.GetProperty("more").GetBoolean());

        foreach (var sql in new[] { $"DELETE FROM {quoted}", $"SELECT 1; DELETE FROM {quoted}", $"UPDATE {quoted} SET name = 'x'", "" }) await Fail(server, "database-query", new { query = sql });
        await Fail(server, "database-query", new { query = "SELECT * FROM no_such_table" });
        await Fail(server, "database-query", new { query = "SELECT 1", connection = "no_such_connection" });
        // A write that starts like a read: refused by the database, or rolled back.
        if (driver is "sqlite" or "pgsql") await Fail(server, "database-query", new { query = $"WITH x AS (SELECT 1 AS n) DELETE FROM {quoted}" });
        Assert.NotNull(await User.Find(user.Id));
        // The connection can still write afterwards.
        user.Name = "Changed";
        await user.Save();
        Assert.Equal("Changed", (await User.FindOrFail(user.Id)).Name);
    });

    [Fact]
    public async Task Logs_of_the_application_and_the_browser()
    {
        var id = Guid.NewGuid().ToString("N");
        app.Services.GetRequiredService<ILogger<BoostTest>>().LogError(new InvalidOperationException("because " + id), "Broken {Id}", id);
        app.Services.GetRequiredService<ILogger<BoostTest>>().LogWarning("Careful {Id}", id);

        var client = app.Browser();
        async Task<HttpResponseMessage> Send(string origin, string body)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/_dotblaze/boost/browser-logs") { Content = new StringContent(body, Encoding.UTF8, "text/plain") };
            request.Headers.Add("Origin", origin);
            return await client.SendAsync(request);
        }
        var message = JsonSerializer.Serialize(new[] { new { level = "error", message = "ReferenceError " + id, url = "http://localhost/posts" } });
        Assert.Equal(HttpStatusCode.NoContent, (await Send("http://localhost", message)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send("http://evil.example", message.Replace(id, "evil"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send("http://localhost", "no json")).StatusCode);

        await app.Mcp(async server =>
        {
            var error = await Call(server, "last-error");
            Assert.Contains("Broken " + id, error);
            Assert.Contains("because " + id, error);
            Assert.Contains("Careful " + id, await Call(server, "read-log-entries", new { entries = 200, level = "warning" }));
            await Fail(server, "read-log-entries", new { level = "loud" });
            var browser = await Call(server, "browser-logs");
            Assert.Contains($"ReferenceError {id} (http://localhost/posts)", browser);
            Assert.DoesNotContain("evil", browser);
        });
    }

    [Fact]
    public async Task Pages_get_the_script_and_other_responses_do_not()
    {
        async Task<(string Body, HttpResponseMessage Response)> Get(string path, string accept)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.TryAddWithoutValidation("Accept", accept);
            var response = await app.Browser().SendAsync(request);
            return (await response.Content.ReadAsStringAsync(), response);
        }
        Assert.EndsWith("<script src=\"/_dotblaze/boost/browser.js\"></script>", (await Get("/login", "text/html,*/*")).Body);
        Assert.Contains("boost/browser.js", (await Get("/no-such-page", "text/html")).Body);
        Assert.DoesNotContain("boost/browser.js", (await Get("/login", "*/*")).Body);
        Assert.Equal(HttpStatusCode.Redirect, (await Get("/posts", "text/html")).Response.StatusCode);
        var (script, response) = await Get("/_dotblaze/boost/browser.js", "*/*");
        Assert.Contains("sendBeacon", script);
        Assert.StartsWith("text/javascript", response.Content.Headers.ContentType!.ToString());
        Assert.DoesNotContain("boost/browser.js", (await Get("/_dotblaze/echo.js", "text/html")).Body);
    }

    [Theory]
    [InlineData("validation", "form request validation")]
    [InlineData("queues", "retry failed jobs")]
    [InlineData("live-features-file-uploads", "live file uploads")]
    [InlineData("scheduling", "task scheduling sub-minute")]
    [InlineData("database-testing", "RefreshDatabase")]
    public Task Docs_are_found(string page, string query) => app.Mcp(async server =>
    {
        var found = await Call(server, "search-docs", new { queries = new[] { query } });
        Assert.Contains($"Page: {page}#", found);
        Assert.InRange(found.Length, 100, 17000);
    });

    [Fact]
    public Task Search_answers_every_query_and_says_when_there_is_nothing() => app.Mcp(async server =>
    {
        var found = await Call(server, "search-docs", new { queries = new[] { "passkeys", "cashier paddle" }, tokenLimit = 6000 });
        Assert.Contains("Page: passkeys", found);
        Assert.Contains("Page: cashier", found);
        Assert.StartsWith("Nothing found", await Call(server, "search-docs", new { queries = new[] { "zzzqqq" } }));
    });

    [Fact]
    public async Task Outside_development_nothing_is_registered()
    {
        await using var testing = new BlogApp();
        var client = testing.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/_dotblaze/boost/browser.js")).StatusCode);
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "text/html");
        Assert.DoesNotContain("boost", await client.GetStringAsync("/login"));
        var output = new StringWriter();
        Assert.Equal(1, await Commands.Run(testing.Services, ["mcp:start", BoostServer.Id], output, output));
        Assert.Contains("Unknown local MCP server", output.ToString());
    }
}

public sealed class BoostInstallTest : IDisposable
{
    readonly string parent = Directory.CreateTempSubdirectory("dotblaze-boost-").FullName;
    readonly string root;

    public BoostInstallTest() => root = Directory.CreateDirectory(Path.Combine(parent, "Shop")).FullName;
    public void Dispose() => Directory.Delete(parent, recursive: true);

    string Read(string path) => File.ReadAllText(Path.Combine(root, path));
    void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, path))!);
        File.WriteAllText(Path.Combine(root, path), text);
    }

    async Task<(int Code, string Output)> Run(params string[] args)
    {
        var services = new ServiceCollection();
        services.AddSingleton(new AppAssembly(typeof(BoostServer).Assembly));
        services.AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment>(new Microsoft.Extensions.Hosting.Internal.HostingEnvironment { ContentRootPath = root });
        services.AddSingleton<Microsoft.Extensions.Configuration.IConfiguration>(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        await using var provider = services.BuildServiceProvider();
        var output = new StringWriter();
        return (await Commands.Run(provider, args, output, output), output.ToString());
    }

    [Fact]
    public async Task Install_keeps_what_others_wrote_and_repeats_without_changes()
    {
        Write("CLAUDE.md", "# My notes\n");
        Write(".mcp.json", """{ "mcpServers": { "other": { "command": "x" } }, "extra": 1 }""");
        Write(".codex/config.toml", "model = \"m\"\n");
        Write(".ai/guidelines/shop.md", "Prices are in cents.");
        Write(".ai/skills/invoices/SKILL.md", "---\nname: invoices\n---\n");
        Assert.Equal(0, (await Run("boost:install", "--agents=claude_code,codex,copilot")).Code);

        Assert.StartsWith("# My notes\n\n<dotblaze-boost-guidelines>\n# DotBlaze guidelines", Read("CLAUDE.md"));
        Assert.Contains("Prices are in cents.", Read("AGENTS.md"));
        Assert.Contains("## Panel", Read("AGENTS.md"));   // installed beside this test
        var json = JsonDocument.Parse(Read(".mcp.json")).RootElement;
        Assert.Equal("x", json.GetProperty("mcpServers").GetProperty("other").GetProperty("command").GetString());
        Assert.Equal("dotnet", json.GetProperty("mcpServers").GetProperty("dotblaze-boost").GetProperty("command").GetString());
        Assert.Equal(1, json.GetProperty("extra").GetInt32());
        Assert.True(JsonDocument.Parse(Read(".vscode/mcp.json")).RootElement.GetProperty("servers").TryGetProperty("dotblaze-boost", out _));
        Assert.StartsWith("model = \"m\"\n\n[mcp_servers.dotblaze-boost]\ncommand = \"dotnet\"\nargs = [\"run\", \"--no-build\"", Read(".codex/config.toml"));
        foreach (var folder in new[] { ".claude", ".agents", ".github" })
        {
            Assert.Contains("name: live-development", Read($"{folder}/skills/live-development/SKILL.md"));
            Assert.Contains("name: invoices", Read($"{folder}/skills/invoices/SKILL.md"));
            Assert.False(Directory.Exists(Path.Combine(root, folder, "skills/dusk-testing")));   // not installed
        }

        Assert.Contains("up to date", (await Run("boost:update")).Output);
        Write(".ai/guidelines/shop.md", "Prices are in euros.");
        Write(".ai/skills/live-development/SKILL.md", "ours");
        Assert.Equal(0, (await Run("boost:update")).Code);
        Assert.StartsWith("# My notes\n\n<dotblaze", Read("CLAUDE.md"));
        Assert.Contains("in euros", Read("CLAUDE.md"));
        Assert.DoesNotContain("in cents", Read("CLAUDE.md"));
        Assert.Equal("ours", Read(".claude/skills/live-development/SKILL.md"));
    }

    [Fact]
    public async Task Install_finds_agents_and_refuses_what_it_cannot_read()
    {
        var (code, output) = await Run("boost:install");
        Assert.Equal(1, code);
        Assert.Contains("--agents=claude_code", output);
        Assert.Equal(1, (await Run("boost:install", "--agents=clippy")).Code);
        Assert.Equal(1, (await Run("boost:update")).Code);

        Write(".cursor/mcp.json", "{ // mine\n }");
        Assert.Equal(1, (await Run("boost:install")).Code);
        Assert.Equal("{ // mine\n }", Read(".cursor/mcp.json"));
        Assert.False(File.Exists(Path.Combine(root, "AGENTS.md")));

        File.Delete(Path.Combine(root, ".cursor/mcp.json"));
        Assert.Equal(0, (await Run("boost:install", "--no-skills", "--no-mcp")).Code);
        Assert.True(File.Exists(Path.Combine(root, "AGENTS.md")));
        Assert.False(File.Exists(Path.Combine(root, "CLAUDE.md")));
        Assert.False(Directory.Exists(Path.Combine(root, ".cursor/skills")));
        Assert.False(File.Exists(Path.Combine(root, ".cursor/mcp.json")));
    }

    [Fact]
    public async Task The_dusk_skill_needs_a_test_project_with_dusk()
    {
        await Run("boost:install", "--agents=claude_code");
        Assert.False(File.Exists(Path.Combine(root, ".claude/skills/dusk-testing/SKILL.md")));
        Write("../Shop.Tests/Shop.Tests.csproj", """<PackageReference Include="DotBlaze.Dusk" Version="1" />""");
        await Run("boost:update");
        Assert.Contains("DuskApp", Read(".claude/skills/dusk-testing/SKILL.md"));
    }

    [Fact]
    public void Rules_are_filed_by_glob_and_indexed()
    {
        var tools = new RuleTools(new Microsoft.Extensions.Hosting.Internal.HostingEnvironment { ContentRootPath = root });
        Assert.Equal("Recorded in .ai/rules/app-models.md.", tools.RecordRule("app/Models/**", "Money", "Integer cents."));
        tools.RecordRule("app/Models/**", "Names", "Singular.\n## Not a rule");
        tools.RecordRule("app/Models/**", "money", "Integer cents, never double.");
        tools.RecordRule("**", "Language", "English comments.");
        var rules = Read(".ai/rules/app-models.md");
        Assert.StartsWith("---\npaths:\n  - \"app/Models/**\"\n---\n", rules);
        Assert.Contains("## money\n\nInteger cents, never double.\n\n## Names\n\nSingular.\n### Not a rule\n", rules);
        Assert.DoesNotContain("## Money", rules);
        Assert.Contains("| app/Models/** | .ai/rules/app-models.md |\n| ** | .ai/rules/general.md |", Read(".ai/rules/index.md"));
        Assert.Throws<ModelContextProtocol.McpException>(() => tools.RecordRule("../**", "x", "y"));
        Assert.Throws<ModelContextProtocol.McpException>(() => tools.RecordRule("**", " ", "y"));
    }
}
