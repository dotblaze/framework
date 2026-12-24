using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace DotBlaze.Cli;

/// <summary>
/// The Docker development environment, like Laravel Sail. <c>sail:install</c> writes compose.yaml and docker/Dockerfile;
/// <c>sail</c> runs Docker Compose, and commands inside the containers.
/// </summary>
internal static class Sail
{
    /// <summary>
    /// Compose: the service in compose.yaml. App: environment of the app container, where it finds the service; the same .env then
    /// also works outside Docker. Env: values for .env, written when they are empty or absent (DB_CONNECTION always).
    /// Package: what the application needs to use it.
    /// </summary>
    record Service(string Compose, string[] App, (string Key, string Value)[] Env, string? Volume = null, bool Health = true, string? Package = null);

    static readonly Dictionary<string, Service> Services = new()
    {
        ["pgsql"] = new("""
              pgsql:
                image: postgres:17-alpine
                ports: ["${FORWARD_DB_PORT:-5432}:5432"]
                environment:
                  POSTGRES_DB: "${DB_DATABASE}"
                  POSTGRES_USER: "${DB_USERNAME}"
                  POSTGRES_PASSWORD: "${DB_PASSWORD}"
                volumes: ["sail-pgsql:/var/lib/postgresql/data"]
                healthcheck:
                  test: ["CMD-SHELL", "pg_isready -q -h 127.0.0.1 -d $$POSTGRES_DB -U $$POSTGRES_USER"]
                  interval: 3s
                  timeout: 5s
                  retries: 20
            """, ["DB_HOST: pgsql", "DB_PORT: \"5432\""],
            [("DB_CONNECTION", "pgsql"), ("DB_DATABASE", "dotblaze"), ("DB_USERNAME", "sail"), ("DB_PASSWORD", "password")], "sail-pgsql", Package: "DotBlaze.Database.Postgres"),
        ["mysql"] = new("""
              mysql:
                image: mysql:8.4
                ports: ["${FORWARD_DB_PORT:-3306}:3306"]
                environment:
                  MYSQL_ROOT_PASSWORD: "${DB_PASSWORD}"
                  MYSQL_DATABASE: "${DB_DATABASE}"
                  MYSQL_USER: "${DB_USERNAME}"
                  MYSQL_PASSWORD: "${DB_PASSWORD}"
                volumes: ["sail-mysql:/var/lib/mysql"]
                healthcheck:
                  # Over TCP: the server that initializes the database only listens on the socket.
                  test: ["CMD-SHELL", "mysqladmin ping -h 127.0.0.1 -u root -p$$MYSQL_ROOT_PASSWORD --silent"]
                  interval: 3s
                  timeout: 5s
                  retries: 40
            """, ["DB_HOST: mysql", "DB_PORT: \"3306\""],
            [("DB_CONNECTION", "mysql"), ("DB_DATABASE", "dotblaze"), ("DB_USERNAME", "sail"), ("DB_PASSWORD", "password")], "sail-mysql", Package: "DotBlaze.Database.MySql"),
        ["redis"] = new("""
              redis:
                image: redis:8-alpine
                ports: ["${FORWARD_REDIS_PORT:-6379}:6379"]
                volumes: ["sail-redis:/data"]
                healthcheck:
                  test: ["CMD", "redis-cli", "ping"]
                  interval: 3s
                  timeout: 5s
                  retries: 20
            """, ["REDIS_HOST: redis"], [("REDIS_HOST", "127.0.0.1")], "sail-redis", Package: "DotBlaze.Redis"),
        ["mailpit"] = new("""
              mailpit:
                image: axllent/mailpit:latest
                ports: ["${FORWARD_MAILPIT_PORT:-1025}:1025", "${FORWARD_MAILPIT_DASHBOARD_PORT:-8025}:8025"]
            """, ["MAIL_HOST: mailpit", "mail__default: smtp"], [("MAIL_HOST", "127.0.0.1")], Health: false),
        ["rustfs"] = new("""
              rustfs:
                image: rustfs/rustfs:latest
                ports: ["${FORWARD_RUSTFS_PORT:-9000}:9000", "${FORWARD_RUSTFS_CONSOLE_PORT:-9001}:9001"]
                environment:
                  RUSTFS_ACCESS_KEY: "${AWS_ACCESS_KEY_ID}"
                  RUSTFS_SECRET_KEY: "${AWS_SECRET_ACCESS_KEY}"
                  RUSTFS_CONSOLE_ENABLE: "true"
                volumes: ["sail-rustfs:/data"]
            """, ["AWS_ENDPOINT: http://rustfs:9000", "filesystems__disks__s3__use_path_style_endpoint: \"true\""],
            [("AWS_ACCESS_KEY_ID", "sail"), ("AWS_SECRET_ACCESS_KEY", "password"), ("AWS_BUCKET", "local"), ("AWS_ENDPOINT", "http://127.0.0.1:9000"), ("AWS_USE_PATH_STYLE_ENDPOINT", "true")], "sail-rustfs", Health: false, Package: "DotBlaze.Storage.S3"),
    };

    const string Dockerfile = """
        # The development container of `dotblaze sail`. For production, publish the application instead (docs: Deployment).
        FROM node:22-bookworm-slim AS node

        FROM mcr.microsoft.com/dotnet/sdk:10.0
        COPY --from=node /usr/local/bin/node /usr/local/bin/node
        COPY --from=node /usr/local/lib/node_modules /usr/local/lib/node_modules
        RUN ln -s ../lib/node_modules/npm/bin/npm-cli.js /usr/local/bin/npm && ln -s ../lib/node_modules/npm/bin/npx-cli.js /usr/local/bin/npx

        # Your own user id, so files made in the container belong to you.
        ARG SAIL_UID=1000
        ARG SAIL_GID=1000
        RUN (getent group $SAIL_GID || groupadd -g $SAIL_GID sail) && useradd -o -m -u $SAIL_UID -g $SAIL_GID -s /bin/bash sail \
            && mkdir -p /app/bin /app/obj /home/sail/.nuget && chown -R $SAIL_UID:$SAIL_GID /app /home/sail
        USER sail
        WORKDIR /app

        # Changes on a mounted folder do not always send file events.
        ENV HOME=/home/sail DOTNET_USE_POLLING_FILE_WATCHER=1 DOTNET_WATCH_PROCESS_CLEANUP_TIMEOUT_MS=5000 DOTNET_CLI_TELEMETRY_OPTOUT=1
        CMD ["dotnet", "watch", "--non-interactive", "--no-hot-reload", "run", "--no-launch-profile", "--urls", "http://0.0.0.0:8080"]

        """;

    const string Devcontainer = """
        {
            "name": "DotBlaze",
            "dockerComposeFile": "../compose.yaml",
            "service": "app",
            "workspaceFolder": "/app",
            "remoteUser": "sail",
            "shutdownAction": "stopCompose",
            "customizations": { "vscode": { "extensions": ["ms-dotnettools.csharp"] } }
        }

        """;

    public static int Install(AppProject project, string[] args, TextWriter output, TextWriter error)
    {
        string[] with = ["pgsql", "redis", "mailpit"];
        var (force, devcontainer) = (false, false);
        foreach (var arg in args)
        {
            if (arg == "--force") force = true;
            else if (arg == "--devcontainer") devcontainer = true;
            else if (arg.StartsWith("--with=", StringComparison.Ordinal)) with = arg["--with=".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToArray();
            else { error.WriteLine($"Unknown argument '{arg}'.\nUsage: dotblaze sail:install [--with=pgsql,redis] [--devcontainer] [--force]"); return 1; }
        }
        if (with is ["none"]) with = [];
        if (with.FirstOrDefault(s => !Services.ContainsKey(s)) is { } unknown) { error.WriteLine($"Unknown service '{unknown}'. Choose from {string.Join(", ", Services.Keys)}, or none."); return 1; }
        if (with.Contains("pgsql") && with.Contains("mysql")) { error.WriteLine("Choose one database: pgsql or mysql."); return 1; }

        var files = new List<(string Path, string Text)> { ("compose.yaml", Compose(with)), ("docker/Dockerfile", Dockerfile) };
        if (devcontainer) files.Add((".devcontainer/devcontainer.json", Devcontainer));
        if (!force && files.FirstOrDefault(f => File.Exists(Path.Combine(project.Directory, f.Path))) is { Path: { } exists })
        { error.WriteLine($"{exists} already exists. Use --force to replace it."); return 1; }

        foreach (var (path, text) in files)
        {
            var target = Path.Combine(project.Directory, path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, text.ReplaceLineEndings("\n"));
            output.WriteLine($"Created {path}");
        }
        Cli.CreateEnv(project.Directory, output);
        SetEnv(Path.Combine(project.Directory, ".env"), with.SelectMany(s => Services[s].Env), output);
        var source = File.ReadAllText(project.Path);
        foreach (var package in with.Select(s => Services[s].Package).OfType<string>().Where(p => !Regex.IsMatch(source, $@"[""/\\]{Regex.Escape(p)}(\.csproj)?""")))
            output.WriteLine($"Add the package: dotnet add package {package}");
        if (with.Contains("rustfs")) output.WriteLine("Create the bucket [local] at http://localhost:9001 before you use the s3 disk.");
        output.WriteLine("Start with: dotblaze sail up");
        return 0;
    }

    static string Compose(string[] with)
    {
        var text = new StringBuilder("""
            # Development only. Written by `dotblaze sail:install`; change it as you like.
            services:
              app:
                build:
                  context: docker
                  args:
                    SAIL_UID: "${SAIL_UID:-1000}"
                    SAIL_GID: "${SAIL_GID:-1000}"
                init: true
                ports: ["${APP_PORT:-5000}:8080"]
                volumes:
                  - .:/app
                  # Not shared with your computer: builds of another system do not work here.
                  - sail-bin:/app/bin
                  - sail-obj:/app/obj
                  - sail-nuget:/home/sail/.nuget

            """);
        if (with.Length > 0)
        {
            text.Append("    environment:\n");
            foreach (var line in with.SelectMany(s => Services[s].App)) text.Append($"      {line}\n");
            text.Append("    depends_on:\n");
            foreach (var name in with) text.Append($"      {name}: {{ condition: {(Services[name].Health ? "service_healthy" : "service_started")} }}\n");
        }
        // The indentation of the raw strings above ends up as two spaces.
        foreach (var name in with) text.Append('\n').Append(Services[name].Compose).Append('\n');
        text.Append("\nvolumes:\n");
        foreach (var volume in new[] { "sail-bin", "sail-obj", "sail-nuget" }.Concat(with.Select(s => Services[s].Volume).OfType<string>())) text.Append($"  {volume}:\n");
        return text.ToString();
    }

    static void SetEnv(string path, IEnumerable<(string Key, string Value)> values, TextWriter output)
    {
        var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : [];
        var changed = new List<string>();
        foreach (var (key, value) in values)
        {
            var at = lines.FindIndex(l => l.StartsWith(key + "=", StringComparison.Ordinal));
            if (at >= 0 && (lines[at] == $"{key}={value}" || lines[at].Length > key.Length + 1 && key != "DB_CONNECTION")) continue;
            if (at < 0) lines.Add($"{key}={value}"); else lines[at] = $"{key}={value}";
            changed.Add(key);
        }
        if (changed.Count == 0) return;
        File.WriteAllLines(path, lines);
        output.WriteLine($"Set {string.Join(", ", changed)} in .env");
    }

    static readonly string[] ComposeCommands =
        ["up", "down", "start", "stop", "restart", "ps", "logs", "build", "pull", "push", "config", "exec", "run", "rm", "kill", "top", "images", "port", "stats", "events", "pause", "unpause", "cp", "ls", "version"];

    /// <summary>The arguments for <c>docker</c>, or null for <c>sail</c> without a command.</summary>
    internal static string[]? Arguments(AppProject project, string[] args, bool terminal)
    {
        if (args is [] or ["--help"] or ["-h"]) return null;
        var rest = args[1..];
        // Without a terminal, exec must not ask for one.
        string[] Exec(string service, params string[] command) => ["compose", "exec", .. terminal ? Array.Empty<string>() : ["-T"], service, .. command, .. rest];
        return args[0] switch
        {
            var c when ComposeCommands.Contains(c) => ["compose", .. args],
            "shell" or "bash" => Exec("app", "bash"),
            "root-shell" => ["compose", "exec", "-u", "root", .. terminal ? Array.Empty<string>() : ["-T"], "app", "bash", .. rest],
            "dotnet" or "node" or "npm" or "npx" => Exec("app", args[0]),
            "psql" => Exec("pgsql", "sh", "-c", "exec psql -U \"$POSTGRES_USER\" -d \"$POSTGRES_DB\" \"$@\"", "psql"),
            "mysql" => Exec("mysql", "sh", "-c", "exec mysql -u\"$MYSQL_USER\" -p\"$MYSQL_PASSWORD\" \"$MYSQL_DATABASE\" \"$@\"", "mysql"),
            "redis" => Exec("redis", "redis-cli"),
            _ => ["compose", "exec", .. terminal ? Array.Empty<string>() : ["-T"], "app", "dotnet", "run", "--no-launch-profile", "--project", Path.GetFileName(project.Path), "--", .. args],
        };
    }

    public static async Task<int> Run(AppProject project, string[] args, TextWriter output, TextWriter error)
    {
        var arguments = Arguments(project, args, !Console.IsInputRedirected && !Console.IsOutputRedirected);
        if (arguments is null) { output.WriteLine(Help); return 0; }
        if (!File.Exists(Path.Combine(project.Directory, "compose.yaml"))) { error.WriteLine("No compose.yaml here. Run dotblaze sail:install first."); return 1; }

        // Docker would create missing mount points as root.
        foreach (var folder in new[] { "bin", "obj" }) Directory.CreateDirectory(Path.Combine(project.Directory, folder));
        var start = new ProcessStartInfo("docker") { WorkingDirectory = project.Directory };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        if (!OperatingSystem.IsWindows())
        {
            start.Environment.TryAdd("SAIL_UID", getuid().ToString());
            start.Environment.TryAdd("SAIL_GID", getgid().ToString());
        }
        try { return await Cli.Run(start); }
        catch (System.ComponentModel.Win32Exception) { error.WriteLine("Docker was not found. Install Docker with the Compose plugin."); return 1; }
    }

    [DllImport("libc")] static extern uint getuid();
    [DllImport("libc")] static extern uint getgid();

    const string Help = """
        Usage:
          dotblaze sail up [-d]          Start the containers (-d: in the background)
          dotblaze sail down [-v]        Stop and remove them (-v: with their data)
          dotblaze sail ps|logs|build    Any Docker Compose command
          dotblaze sail shell            A shell in the app container (root-shell: as root)
          dotblaze sail dotnet|npm|npx   Run a tool in the app container
          dotblaze sail psql|mysql|redis The client of a service
          dotblaze sail <command>        Run an application command in the container, e.g. migrate, queue:work
        """;
}
