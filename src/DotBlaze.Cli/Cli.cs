using System.Diagnostics;
using System.Text.RegularExpressions;

namespace DotBlaze.Cli;

/// <summary>
/// The <c>dotblaze</c> tool. <c>new</c>, <c>serve</c>, and core generators run here; every other command is
/// forwarded to the application (<c>dotnet run -- &lt;args&gt;</c>), including package-owned make:* commands.
/// </summary>
internal static partial class Cli
{
    /// <summary>Like Laravel's create-project: .env from .env.example, with a new APP_KEY.</summary>
    internal static void CreateEnv(string directory, TextWriter output)
    {
        var env = Path.Combine(directory, ".env");
        var example = Path.Combine(directory, ".env.example");
        if (File.Exists(env) || !File.Exists(example)) return;
        var key = "base64:" + Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        var lines = File.ReadAllLines(example).Select(l => l.StartsWith("APP_KEY=", StringComparison.Ordinal) ? $"APP_KEY={key}" : l);
        File.WriteAllLines(env, lines);
        output.WriteLine("Created .env with a new APP_KEY.");
    }

    public static async Task<int> Execute(string[] args, string cwd, TextWriter output, TextWriter error)
    {
        if (args is ["--version"] or ["-V"])
        {
            var assembly = typeof(Cli).Assembly;
            var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];
            output.WriteLine($"DotBlaze CLI {version ?? assembly.GetName().Version?.ToString(3)}");
            return 0;
        }
        if (args is [] or ["--help"] or ["-h"])
        {
            output.WriteLine(Help);
            return 0;
        }

        if (args[0] == "new")
        {
            if (args.Length < 2 || args[1].StartsWith('-'))
            {
                error.WriteLine("Usage: dotblaze new <Name> [dotnet new options]");
                return 1;
            }
            var options = args[2..];
            var clients = options.Where(s => s.StartsWith("--spa=", StringComparison.Ordinal)).ToArray();
            if (clients.Length > 1 || clients.Length == 1 && !Generators.SpaClients.Contains(clients[0][6..]))
            { error.WriteLine("Choose --spa=vue, --spa=react, --spa=inertia-vue or --spa=inertia-react."); return 1; }
            var destination = Path.Combine(cwd, args[1]);
            if (clients.Length > 0 && (options.Length != 1 || Directory.Exists(destination) && Directory.EnumerateFileSystemEntries(destination).Any()))
            { error.WriteLine("Use --spa with an empty destination and no additional template options."); return 1; }
            var created = await Run(cwd, ["new", "dotblaze-app", "-n", args[1], "-o", args[1], .. options.Where(option => !clients.Contains(option))]);
            if (created != 0) return created;
            CreateEnv(destination, output);
            if (clients.Length == 0) return 0;
            return AppProject.Find(destination) is { } target ? Generators.Spa(target, clients[0][6..], output, error) : 1;
        }

        if (args[0] == "doctor") return await Doctor.Run(args[1..], cwd, output);

        var project = AppProject.Find(cwd);
        if (project is null)
        {
            error.WriteLine("No DotBlaze application found: run dotblaze inside an app folder (a .csproj that references DotBlaze).");
            return 1;
        }

        if (args[0] == "sail:install") return Sail.Install(project, args[1..], output, error);
        if (args[0] == "sail") return await Sail.Run(project, args[1..], output, error);

        if (args[0] == "serve") return await Run(project.Directory, ServeArguments(project.Path, args[1..]));

        if (Generators.All.TryGetValue(args[0], out var builtIn))
            return builtIn.Run(project, args[1..], output, error);

        var code = await Run(project.Directory, CommandArguments(project.Path, args));
        if (args[0] == "list" && code == 0)
        {
            // After the app's list, whose ungrouped commands come first.
            output.WriteLine(" dotblaze");
            output.WriteLine($"  {"new",-20} Create a new application");
            output.WriteLine($"  {"serve",-20} Run the web server (--watch to rebuild/restart)");
            output.WriteLine($"  {"sail",-20} Use the Docker development environment");
            output.WriteLine($"  {"sail:install",-20} Create a Docker development environment");
            output.WriteLine(" make");
            foreach (var (name, generator) in Generators.All) output.WriteLine($"  {name,-20} {generator.Description}");
        }
        return code;
    }

    // Protocol servers run a prebuilt application; build and launch-profile output would corrupt stdout.
    internal static string[] CommandArguments(string project, string[] args) => args is ["mcp:start", ..]
        ? ["run", "--no-build", "--no-launch-profile", "--project", project, "--", .. args]
        : ["run", "--project", project, "--", .. args];

    internal static string[] ServeArguments(string project, string[] args)
    {
        var separator = Array.IndexOf(args, "--");
        var watch = Array.IndexOf(args, "--watch", 0, separator < 0 ? args.Length : separator);
        if (watch < 0) return ["run", "--project", project, .. args];
        // Blade translation is an MSBuild task; managed hot reload alone does not rerun it.
        return ["watch", "--no-hot-reload", "--project", project, "run", .. args.Take(watch), .. args.Skip(watch + 1)];
    }

    const string Help = """
        DotBlaze CLI

        Usage:
          dotblaze --version           Show the installed CLI version (-V)
          dotblaze doctor [--json] [--connect]  Check the application and optionally read migration status
          dotblaze new <Name> [--spa=vue|react|inertia-vue|inertia-react]  Create a new application
          dotblaze serve               Run the web server (dotnet run)
          dotblaze serve --watch       Watch files and rebuild/restart (including Blade)
          dotblaze sail:install        Create a Docker development environment, then: dotblaze sail up
          dotblaze make:<type> <Name>  Generate code; run `dotblaze list` for the generators
          dotblaze <command> [args]    Run an application command, e.g. migrate, queue:work, route:list
        """;

    /// <summary>How <c>dotnet</c> is started, also for the watcher.</summary>
    internal static ProcessStartInfo StartInfo(string cwd, string[] args)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = cwd };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        // Some SDKs kill `dotnet run` right away on a restart. The app then keeps running, holds the port and serves the old
        // views, so give it time to stop.
        if (args is ["watch", ..]) start.Environment.TryAdd("DOTNET_WATCH_PROCESS_CLEANUP_TIMEOUT_MS", "5000");
        return start;
    }

    /// <summary>Runs <c>dotnet</c> with the console attached and returns its exit code.</summary>
    static Task<int> Run(string cwd, string[] args) => Run(StartInfo(cwd, args));

    internal static async Task<int> Run(ProcessStartInfo start)
    {
        using var process = Process.Start(start)!;
        // The child gets Ctrl+C itself (same console); stay alive until it has finished its shutdown.
        ConsoleCancelEventHandler ignore = (_, e) => e.Cancel = true;
        Console.CancelKeyPress += ignore;
        try
        {
            await process.WaitForExitAsync();
            return process.ExitCode;
        }
        finally { Console.CancelKeyPress -= ignore; }
    }
}

/// <summary>The application the tool works on: the nearest .csproj (searching upward) that references DotBlaze.</summary>
internal sealed partial record AppProject(string Path, string RootNamespace)
{
    public string Directory => System.IO.Path.GetDirectoryName(Path)!;

    public static AppProject? Find(string from)
    {
        for (var dir = new DirectoryInfo(from); dir is not null; dir = dir.Parent)
        {
            foreach (var file in dir.GetFiles("*.csproj"))
            {
                var xml = File.ReadAllText(file.FullName);
                if (!References().IsMatch(xml)) continue;
                var ns = RootNamespaceTag().Match(xml) is { Success: true } m ? m.Groups[1].Value.Trim() : System.IO.Path.GetFileNameWithoutExtension(file.Name);
                return new AppProject(file.FullName, ns);
            }
        }
        return null;
    }

    // PackageReference Include="DotBlaze" or a ProjectReference to DotBlaze.csproj (not the driver packages alone).
    [GeneratedRegex(@"Include=""(DotBlaze|[^""]*[\\/]DotBlaze\.csproj)""")]
    private static partial Regex References();

    [GeneratedRegex(@"<RootNamespace>([^<]+)</RootNamespace>")]
    private static partial Regex RootNamespaceTag();
}
