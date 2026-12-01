using System.IO.Pipelines;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace DotBlaze.Mcp.Testing;

/// <summary>Exercises the actual MCP protocol in memory without opening a port.</summary>
public sealed class TestServer : IAsyncDisposable
{
    readonly McpServer server;
    readonly Task running;
    readonly CancellationTokenSource stopping;
    readonly AsyncServiceScope scope;
    public McpClient Client { get; }

    TestServer(McpServer server, Task running, CancellationTokenSource stopping, AsyncServiceScope scope, McpClient client)
    {
        this.server = server; this.running = running; this.stopping = stopping; this.scope = scope; Client = client;
    }

    public static async Task<TestServer> Create<T>(IServiceProvider services, CancellationToken cancellationToken = default) where T : Server, new()
    {
        var scope = services.CreateAsyncScope();
        var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var input = new Pipe();
        var output = new Pipe();
        var options = new T().CreateOptions(scope.ServiceProvider);
        var server = McpServer.Create(new StreamServerTransport(input.Reader.AsStream(), output.Writer.AsStream()), options, serviceProvider: scope.ServiceProvider);
        var running = server.RunAsync(stopping.Token);
        try
        {
            var client = await McpClient.CreateAsync(new StreamClientTransport(input.Writer.AsStream(), output.Reader.AsStream()), cancellationToken: cancellationToken);
            return new(server, running, stopping, scope, client);
        }
        catch
        {
            await stopping.CancelAsync();
            await server.DisposeAsync();
            try { await running; } catch (OperationCanceledException) { }
            stopping.Dispose();
            await scope.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try { await Client.DisposeAsync(); }
        finally
        {
            await stopping.CancelAsync();
            try { await running; } catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
            finally { await server.DisposeAsync(); stopping.Dispose(); await scope.DisposeAsync(); }
        }
    }
}
