using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace DotBlaze.Cli.Tests;

/// <summary>A copy of templates/dotblaze-app that references the framework source instead of the package.</summary>
public sealed class TempApp : IDisposable
{
    // In a folder of its own, because make:test creates a project next to the application.
    readonly string root;
    public string Dir { get; }

    public TempApp()
    {
        root = Path.Combine(Path.GetTempPath(), "dotblaze-cli-" + Guid.NewGuid().ToString("N")[..8]);
        Dir = Path.Combine(root, "Blog");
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

    public void ReferenceAi() => Reference("src/DotBlaze.AI/DotBlaze.AI.csproj");

    public void Reference(string relative)
    {
        var project = Path.Combine(Dir, "Blog.csproj");
        var reference = Path.Combine(RepoRoot(), relative);
        File.WriteAllText(project, File.ReadAllText(project).Replace("</Project>",
            $"<ItemGroup><ProjectReference Include=\"{reference}\" /></ItemGroup></Project>"));
    }

    public Task<(int Code, string Output)> CliProcess(params string[] args) => GeneratorTest.Dotnet(Dir,
        [typeof(Cli).Assembly.Location, .. args]);

    static string RepoRoot([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public class GeneratorTest
{
    [Fact]
    public void Mcp_stdio_uses_a_prebuilt_app_without_launch_profile_output()
    {
        Assert.Equal(["run", "--no-build", "--no-launch-profile", "--project", "app with spaces/Blog.csproj", "--", "mcp:start", "weather"],
            Cli.CommandArguments("app with spaces/Blog.csproj", ["mcp:start", "weather"]));
        Assert.Equal(["run", "--project", "Blog.csproj", "--", "list"], Cli.CommandArguments("Blog.csproj", ["list"]));
    }

    [Fact]
    public void Serve_watch_uses_dotnet_watch_and_preserves_forwarded_arguments()
    {
        const string project = "app with spaces/Blog.csproj";
        Assert.Equal(["run", "--project", project], Cli.ServeArguments(project, []));
        Assert.Equal(["watch", "--no-hot-reload", "--project", project, "run"], Cli.ServeArguments(project, ["--watch"]));
        // The watcher waits for the app to stop before it starts the next one.
        Assert.Equal("5000", Cli.StartInfo(".", Cli.ServeArguments(project, ["--watch"])).Environment["DOTNET_WATCH_PROCESS_CLEANUP_TIMEOUT_MS"]);
        Assert.False(Cli.StartInfo(".", Cli.ServeArguments(project, [])).Environment.ContainsKey("DOTNET_WATCH_PROCESS_CLEANUP_TIMEOUT_MS"));
        Assert.Equal(["run", "--project", project, "--urls", "http://localhost:5050"],
            Cli.ServeArguments(project, ["--urls", "http://localhost:5050"]));
        Assert.Equal(["watch", "--no-hot-reload", "--project", project, "run", "--no-launch-profile", "--", "--urls", "http://localhost:5050"],
            Cli.ServeArguments(project, ["--no-launch-profile", "--watch", "--", "--urls", "http://localhost:5050"]));
        Assert.Equal(["run", "--project", project, "--", "--watch"], Cli.ServeArguments(project, ["--", "--watch"]));
        Assert.Equal(["watch", "--no-hot-reload", "--project", project, "run", "--", "--watch"], Cli.ServeArguments(project, ["--watch", "--", "--watch"]));
    }

    [Theory]
    [InlineData("--version")]
    [InlineData("-V")]
    public async Task Version_is_local_even_outside_an_application(string flag)
    {
        var output = new StringWriter();
        Assert.Equal(0, await Cli.Execute([flag], Path.GetTempPath(), output, TextWriter.Null));
        Assert.Matches(@"^DotBlaze CLI \d+\.\d+\.\d+", output.ToString());
    }

    [Fact]
    public async Task Help_documents_hot_reload()
    {
        var output = new StringWriter();
        Assert.Equal(0, await Cli.Execute(["--help"], Path.GetTempPath(), output, TextWriter.Null));
        Assert.Contains("dotblaze serve --watch", output.ToString());
    }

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

    [Fact]
    public async Task Optional_package_commands_are_only_available_when_their_package_is_installed()
    {
        using var app = new TempApp();
        var before = await app.CliProcess("list");
        Assert.True(before.Code == 0, before.Output);
        foreach (var name in new[] { "make:agent", "make:agent-middleware", "make:tool", "make:courier-label", "horizon:clear", "pulse:check", "telescope:prune", "tinker" })
            Assert.DoesNotContain(name, before.Output);
        var missing = await app.CliProcess("make:agent", "Unavailable");
        Assert.Equal(1, missing.Code);
        Assert.Contains("Unknown command 'make:agent'", missing.Output);
        Assert.False(Directory.Exists(Path.Combine(app.Dir, "app/Ai")));

        app.ReferenceAi();
        app.Reference("tests/DotBlaze.TestPackage/DotBlaze.TestPackage.csproj");
        app.Reference("src/DotBlaze.Horizon/DotBlaze.Horizon.csproj");
        app.Reference("src/DotBlaze.Pulse/DotBlaze.Pulse.csproj");
        app.Reference("src/DotBlaze.Telescope/DotBlaze.Telescope.csproj");
        app.Reference("src/DotBlaze.Tinker/DotBlaze.Tinker.csproj");
        var after = await app.CliProcess("list");
        Assert.True(after.Code == 0, after.Output);
        foreach (var name in new[] { "make:agent", "make:agent-middleware", "make:tool", "make:courier-label", "horizon:clear", "pulse:check", "telescope:prune", "tinker" })
            Assert.Contains(name, after.Output);
        Assert.True((await app.CliProcess("make:courier-label", "Shipping")).Code == 0);
        Assert.Contains("namespace Blog.Courier;", app.Read("app/Courier/Shipping.cs"));
        Assert.True((await app.CliProcess("make:agent", "Assistant")).Code == 0);
        Assert.Contains("Agent<Assistant>", app.Read("app/Ai/Agents/Assistant.cs"));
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
            ["make:live", "Clock", "--inline"],
            ["make:live", "Ticker", "--sfc"],
            ["make:cast", "Trimmed"],
            ["make:cast", "Lowercase", "--set"],
            ["make:class", "Services/PaymentGateway"],
            ["make:class", "Clocked"],
            ["make:interface", "Services/IGateway"],
            ["make:enum", "PostStatus"],
            ["make:component", "Forms/TextInput"],
            ["make:view", "reports/Monthly"],
            ["make:exception", "OutOfStock"],
            ["make:exception", "InvalidOrder", "--render", "--report"],
            ["make:job-middleware", "LogDuration"],
            ["make:observer", "PostObserver"],
            ["make:resource", "PostResource"],
            ["make:resource", "Admin/AuditResource", "--model=Post"],
            ["make:resource", "PostJsonResource", "--model=Post", "--json-api"],
            ["make:rule", "Uppercase"],
            ["make:rule", "SlugRule"],
            ["make:auth"],
            ["make:test", "HomeTest"],
            ["make:test", "Services/PriceTest", "--unit"],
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
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(app.Read("resources/views/_ViewImports.blade.html"), "@using Blog.LiveComponents"));
        Assert.Contains("public override LiveView Render() => Html(\"\"\"", app.Read("app/Live/Clock.cs"));
        Assert.False(File.Exists(Path.Combine(app.Dir, "resources", "views", "live", "clock.blade.html")));
        Assert.StartsWith("{{-- Render it with <live:ticker />", app.Read("resources/views/live/ticker.blade.html"));
        Assert.Contains("@code {", app.Read("resources/views/live/ticker.blade.html"));
        Assert.False(File.Exists(Path.Combine(app.Dir, "app", "Live", "Ticker.cs")));
        Assert.Equal(1, (await app.Cli("make:live", "Both", "--inline", "--sfc")).Code);

        Assert.Contains("namespace Blog.Services;", app.Read("app/Services/PaymentGateway.cs"));
        Assert.Contains("namespace Blog;", app.Read("app/Clocked.cs"));
        Assert.Contains("<x-forms.text-input>", app.Read("resources/views/components/forms/text-input.blade.html"));
        Assert.Contains("public static class UppercaseRule", app.Read("app/Rules/Uppercase.cs"));
        Assert.Contains("Slug<T>(", app.Read("app/Rules/SlugRule.cs"));
        Assert.Contains("namespace Blog.Tests.Services;", app.Read("../Blog.Tests/Services/PriceTest.cs"));
        Assert.Equal(1, (await app.Cli("make:test", "HomeTest")).Code);

        // The test project builds the application too, and its first test passes.
        var build = await Dotnet(Path.Combine(app.Dir, "..", "Blog.Tests"), "test");
        Assert.True(build.Code == 0, build.Output);
        Assert.Contains("Passed:     2", build.Output);
        // The single file component's @code block became a class.
        var ticker = Assert.Single(Directory.GetFiles(Path.Combine(app.Dir, "obj"), "ticker.blade.g.cs", SearchOption.AllDirectories));
        Assert.Contains("public partial class Ticker : global::DotBlaze.LiveComponent", File.ReadAllText(ticker));

        // Forwarded to `dotnet run -- ...`: built-in commands, the generated app:send-emails command, and the template's
        // closure command in routes/console.cs.
        foreach (var command in new[] { "migrate", "db:check", "app:send-emails", "inspire" })
            Assert.True((await app.Cli(command)).Code == 0, $"{command} failed");
    }

    internal static async Task<(int Code, string Output)> Dotnet(string dir, params string[] args)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true };
        // MSBuild worker nodes stay alive for reuse (about 15 minutes idle) and can inherit the redirected output, so reading it to
        // the end would wait for them to exit. The variable reaches the `dotnet run` the CLI starts too.
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await stdout + await stderr);
    }
}
