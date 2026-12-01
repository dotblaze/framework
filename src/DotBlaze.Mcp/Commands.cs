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

internal sealed class InspectorCommand(McpRegistry registry) : Command
{
    public override string Signature => "mcp:inspector {server} {--url=}";
    public override string Description => "Print MCP Inspector launch instructions (requires Node.js)";
    public override Task<int> Handle()
    {
        var name = Argument("server")!;
        if (registry.Local.ContainsKey(name))
        {
            Line("Build the application first, then start the Inspector:");
            Line($"npx @modelcontextprotocol/inspector dotnet run --no-build --no-launch-profile -- mcp:start {name}");
        }
        else if (registry.Web.ContainsKey("/" + name.Trim('/')))
        {
            if (!System.Uri.TryCreate(Option("url"), UriKind.Absolute, out var origin) || origin.Scheme is not ("http" or "https"))
            { Error("Supply --url=https://your-running-app for an HTTP server."); return Task.FromResult(1); }
            Line($"npx @modelcontextprotocol/inspector --transport http --server-url {new Uri(origin, "/" + name.Trim('/'))}");
            Line("Set any required Authorization header in the Inspector; never put tokens in shell history.");
        }
        else { Error("Unknown MCP server."); return Task.FromResult(1); }
        return Task.FromResult(0);
    }
}
