using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace DotBlaze.Cli.Tests;

/// <summary>A copy of templates/dotblaze-app that references the framework source instead of the package.</summary>
public sealed class TempApp : IDisposable
{
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "dotblaze-cli-" + Guid.NewGuid().ToString("N")[..8]);

    public TempApp()
    {
        var repo = RepoRoot();
        var template = Path.Combine(repo, "templates", "dotblaze-app");
        foreach (var file in Directory.GetFiles(template, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(template, file);
            if (relative.Split(Path.DirectorySeparatorChar)[0] is "bin" or "obj" or "node_modules" or ".template.config") continue;
            var target = Path.Combine(Dir, relative.Replace("DotBlazeApp.csproj", "Blog.csproj"));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, File.ReadAllText(file).Replace("DotBlazeApp", "Blog"));
        }
        var csproj = Path.Combine(Dir, "Blog.csproj");
        var framework = Path.Combine(repo, "src", "DotBlaze", "DotBlaze.csproj");
        File.WriteAllText(csproj, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(csproj),
                """<PackageReference Include="DotBlaze" Version="[^"]+" />""", _ => $"<ProjectReference Include=\"{framework}\" />")
            // The package imports build/DotBlaze.targets (Blade views); a project reference does not.
            .Replace("</Project>", $"  <Import Project=\"{Path.Combine(repo, "src", "DotBlaze", "build", "DotBlaze.targets")}\" />\n</Project>"));
    }

    public async Task<(int Code, string Output)> Cli(params string[] args)
    {
        var output = new StringWriter();
        var code = await DotBlaze.Cli.Cli.Execute(args, Dir, output, output);
        return (code, output.ToString());
    }

    public string Read(string path) => File.ReadAllText(Path.Combine(Dir, path));

    public void ReferenceAi()
    {
        var project = Path.Combine(Dir, "Blog.csproj");
        var ai = Path.Combine(RepoRoot(), "src", "DotBlaze.AI", "DotBlaze.AI.csproj");
        File.WriteAllText(project, File.ReadAllText(project).Replace("</Project>",
            $"<ItemGroup><ProjectReference Include=\"{ai}\" /></ItemGroup></Project>"));
    }

    static string RepoRoot([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));

    public void Dispose()
    {
        try { Directory.Delete(Dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public class GeneratorTest
{
    [Fact]
    public void New_apps_get_an_env_file_with_a_fresh_app_key()
    {
        using var app = new TempApp();
        File.Delete(Path.Combine(app.Dir, ".env"));
        var output = new StringWriter();
        DotBlaze.Cli.Cli.CreateEnv(app.Dir, output);
        var env = File.ReadAllLines(Path.Combine(app.Dir, ".env"));
        Assert.Matches("^APP_KEY=base64:[A-Za-z0-9+/=]{44}$", env.Single(l => l.StartsWith("APP_KEY=")));
        Assert.Contains("APP_URL=http://localhost:5000", env);

        // An existing .env is left alone.
        var before = File.ReadAllText(Path.Combine(app.Dir, ".env"));
        DotBlaze.Cli.Cli.CreateEnv(app.Dir, output);
        Assert.Equal(before, File.ReadAllText(Path.Combine(app.Dir, ".env")));
    }

    [Fact]
    public async Task Finds_the_app_and_its_root_namespace()
    {
        using var app = new TempApp();
        Directory.CreateDirectory(Path.Combine(app.Dir, "app", "Deep"));
        Assert.Equal("Blog", AppProject.Find(Path.Combine(app.Dir, "app", "Deep"))!.RootNamespace);

        var empty = Path.Combine(Path.GetTempPath(), "dotblaze-none-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(empty);
        try { Assert.Equal(1, await Cli.Execute(["make:model", "Post"], empty, TextWriter.Null, TextWriter.Null)); }
        finally { Directory.Delete(empty); }
    }

    [Fact]
    public async Task Migration_names_pick_the_stub()
    {
        using var app = new TempApp();
        Assert.Equal(0, (await app.Cli("make:migration", "create_posts_table")).Code);
        var create = app.Read("database/migrations/CreatePostsTable.cs");
        Assert.Contains("Schema.Create(\"posts\"", create);
        Assert.Matches(@"\[Migration\(""\d{4}_\d{2}_\d{2}_\d{6}_create_posts_table""\)\]", create);

        Assert.Equal(0, (await app.Cli("make:migration", "add_votes_to_posts_table")).Code);
        Assert.Contains("Schema.Table(\"posts\"", app.Read("database/migrations/AddVotesToPostsTable.cs"));

        Assert.Equal(0, (await app.Cli("make:model", "Category", "-m")).Code);
        Assert.Contains("Schema.Create(\"categories\"", app.Read("database/migrations/CreateCategoriesTable.cs"));
    }

    [Fact]
    public async Task Refuses_to_overwrite_and_rejects_bad_input()
    {
        using var app = new TempApp();
        Assert.Equal(0, (await app.Cli("make:job", "SendEmail")).Code);
        var again = await app.Cli("make:job", "SendEmail");
        Assert.Equal(1, again.Code);
        Assert.Contains("already exists", again.Output);
        Assert.Equal(0, (await app.Cli("make:job", "SendEmail", "--sync", "--force")).Code);
        Assert.DoesNotContain("IShouldQueue", app.Read("app/Jobs/SendEmail.cs"));

        Assert.Equal(1, (await app.Cli("make:job", "../Evil")).Code);
        Assert.Equal(1, (await app.Cli("make:job", "Foo", "--queud")).Code);
        Assert.Equal(1, (await app.Cli("make:listener", "Foo")).Code);
        Assert.Equal(1, (await app.Cli("make:nope", "Foo")).Code);
    }

    [Fact]
    public async Task Make_auth_refuses_when_any_file_exists()
    {
        using var app = new TempApp();
        Directory.CreateDirectory(Path.Combine(app.Dir, "resources", "views", "auth"));
        File.WriteAllText(Path.Combine(app.Dir, "resources", "views", "auth", "Login.blade.html"), "mine");
        Assert.Equal(1, (await app.Cli("make:auth")).Code);
        Assert.False(File.Exists(Path.Combine(app.Dir, "app", "Http", "Controllers", "AuthController.cs")));
    }

    // Acceptance test for the CLI: every generator's output compiles, and forwarded commands run in the app.
    [Fact]
    public async Task Generated_code_compiles_and_app_commands_run()
    {
        using var app = new TempApp();
        app.ReferenceAi();
        string[][] commands =
        [
            ["make:agent", "SupportAgent"],
            ["make:agent", "Sales/Coach"],
            ["make:agent", "ReviewAgent", "--structured"],
            ["make:agent-middleware", "LogPrompts"],
            ["make:tool", "WeatherTool"],
            ["make:model", "Post", "--migration", "--factory"],
            ["make:factory", "Admin/AuditFactory", "--model=Post"],
            ["make:controller", "PostController", "--resource"],
            ["make:controller", "Admin/DashboardController"],
            ["make:controller", "PhotoController", "--resource"],
            ["make:event", "PostPublished"],
            ["make:listener", "NotifyFollowers", "--event=PostPublished", "--queued"],
            ["make:listener", "LogPost", "--event=PostPublished"],
            ["make:job", "ProcessPodcast"],
            ["make:request", "StorePostRequest"],
            ["make:seeder", "PostSeeder"],
            ["make:middleware", "EnsureAdmin"],
            ["make:middleware", "EnsureRole", "--parameters"],
            ["make:provider", "BillingServiceProvider"],
            ["make:command", "SendEmailsCommand"],
            ["make:migration", "add_votes_to_posts_table"],
            ["make:migration", "backfill_votes"],
            ["make:mail", "OrderShipped"],
            ["make:mail", "Billing/InvoiceReady", "--queued"],
            ["make:notification", "InvoicePaid"],
            ["make:notification", "Welcome", "--sync"],
            ["make:policy", "PostPolicy"],
            ["make:policy", "Admin/PhotoPolicy", "--model=Post"],
            ["make:live", "Counter"],
            ["make:live", "SearchUsers"],
            ["make:auth"],
        ];
        foreach (var command in commands)
        {
            var (code, output) = await app.Cli(command);
            Assert.True(code == 0, $"{string.Join(' ', command)}: {output}");
        }
        Assert.Contains("AuthRoutes.Map();", app.Read("app/Providers/RouteServiceProvider.cs"));
        Assert.Contains("Agent<SupportAgent>", app.Read("app/Ai/Agents/SupportAgent.cs"));
        Assert.Contains("namespace Blog.Ai.Agents.Sales;", app.Read("app/Ai/Agents/Sales/Coach.cs"));
        Assert.Contains("[Description(", app.Read("app/Ai/Tools/WeatherTool.cs"));
        Assert.Contains("Structured<Result>", app.Read("app/Ai/Agents/ReviewAgent.cs"));
        Assert.Contains("DelegatingChatClient(inner)", app.Read("app/Ai/Middleware/LogPrompts.cs"));
        Assert.Equal(1, (await app.Cli("make:agent", "SupportAgent")).Code);
        Assert.Equal(1, (await app.Cli("make:tool", "../Unsafe")).Code);
        Assert.Contains("const string Home = \"/\";", app.Read("app/Http/Controllers/AuthController.cs"));
        Assert.Contains("const string Home = \"/\";", app.Read("app/Http/Controllers/EmailVerificationController.cs"));
        Assert.Contains("Name(\"password.reset\")", app.Read("routes/auth.cs"));
        Assert.Contains("Mailable, IShouldQueue", app.Read("app/Mail/Billing/InvoiceReady.cs"));
        Assert.Contains(".Subject(\"Order Shipped\")", app.Read("app/Mail/OrderShipped.cs"));
        Assert.DoesNotContain("IShouldQueue", app.Read("app/Notifications/Welcome.cs"));
        Assert.Contains("Policy<Post>", app.Read("app/Policies/Admin/PhotoPolicy.cs"));
        Assert.Contains("@model SearchUsers", app.Read("resources/views/live/search-users.blade.html"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(app.Read("resources/views/_ViewImports.cshtml"), "@using Blog.LiveComponents"));

        var build = await Dotnet(app.Dir, "build");
        Assert.True(build.Code == 0, build.Output);

        // Forwarded to `dotnet run -- ...`: built-in commands and the generated app:send-emails command.
        foreach (var command in new[] { "migrate", "db:check", "app:send-emails" })
            Assert.True((await app.Cli(command)).Code == 0, $"{command} failed");
    }

    static async Task<(int Code, string Output)> Dotnet(string dir, params string[] args)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await stdout + await stderr);
    }
}
