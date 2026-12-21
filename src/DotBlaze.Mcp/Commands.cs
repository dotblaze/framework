using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

namespace DotBlaze.Mcp;

internal sealed class StartCommand(McpRegistry registry, IServiceProvider services, ILoggerFactory logs) : Command
{
    public override string Signature => "mcp:start {server}";
    public override string Description => "Run a registered MCP server over standard input/output";
    public override async Task<int> Handle()
    {
        if (!registry.Local.TryGetValue(Argument("server")!, out var type)) { Error("Unknown local MCP server."); return 1; }
        var options = Mcp.Options(type, services);
        await using var transport = new StdioServerTransport(options, logs);
        await using var server = McpServer.Create(transport, options, logs, services);
        try { await server.RunAsync(Stopping); }
        catch (OperationCanceledException) when (Stopping.IsCancellationRequested) { }
        return 0;
    }
}

internal sealed class InspectorCommand(McpRegistry registry, IHostEnvironment environment) : Command
{
    public override string Signature => "mcp:inspector {server} {--url=} {--launch}";
    public override string Description => "Show launch instructions or run a project-local MCP Inspector";
    public override async Task<int> Handle()
    {
        var name = Argument("server")!;
        string[] arguments;
        if (registry.Local.ContainsKey(name))
            arguments = ["dotnet", "run", "--no-build", "--no-launch-profile", "--", "mcp:start", name];
        else if (registry.Web.ContainsKey("/" + name.Trim('/')))
        {
            if (!Uri.TryCreate(Option("url"), UriKind.Absolute, out var origin) || origin.Scheme is not ("http" or "https") ||
                origin.UserInfo.Length != 0 || origin.Query.Length != 0 || origin.Fragment.Length != 0)
            { Error("Supply --url=https://your-running-app for an HTTP server."); return 1; }
            arguments = ["--transport", "http", "--server-url", new Uri(origin, "/" + name.Trim('/')).AbsoluteUri];
            Line("Set required Authorization headers in the Inspector.");
        }
        else { Error("Unknown MCP server."); return 1; }

        if (!Flag("launch"))
        {
            Line("npx @modelcontextprotocol/inspector " + string.Join(' ', arguments));
            return 0;
        }

        var root = environment.ContentRootPath;
        var package = Path.Combine(root, "node_modules", "@modelcontextprotocol", "inspector");
        var manifest = Path.Combine(package, "package.json");
        if (!File.Exists(manifest)) { Error("Install @modelcontextprotocol/inspector in this application first."); return 1; }
        try
        {
            using var json = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(manifest, Stopping));
            var bin = json.RootElement.GetProperty("bin");
            var entry = bin.ValueKind == System.Text.Json.JsonValueKind.String ? bin.GetString()
                : bin.TryGetProperty("mcp-inspector", out var main) ? main.GetString() : bin.EnumerateObject().Single().Value.GetString();
            if (string.IsNullOrWhiteSpace(entry) || !File.Exists(Path.Combine(package, entry)))
            { Error("Invalid Inspector entry point."); return 1; }
            var start = new ProcessStartInfo("node") { WorkingDirectory = root, UseShellExecute = false };
            start.ArgumentList.Add(Path.Combine(package, entry));
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = System.Diagnostics.Process.Start(start)!;
            try { await process.WaitForExitAsync(Stopping); }
            finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            return process.ExitCode;
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        { Error("Cannot launch MCP Inspector. Check Node.js and the local Inspector installation."); return 1; }
    }
}
