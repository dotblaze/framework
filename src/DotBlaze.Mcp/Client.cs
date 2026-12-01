using ModelContextProtocol.Authentication;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace DotBlaze.Mcp;

/// <summary>A lazy, disposable connection. Endpoints and commands must be application configuration, never user input.</summary>
public sealed class Client : IAsyncDisposable
{
    readonly Func<IClientTransport> transport;
    readonly SemaphoreSlim connectionLock = new(1, 1);
    McpClient? connection;
    bool disposed;
    TimeSpan timeout = TimeSpan.FromSeconds(30);

    Client(Func<IClientTransport> transport) => this.transport = transport;

    public static Client Web(string endpoint, Func<string?>? token = null, ClientOAuthOptions? oauth = null) => new(() =>
    {
        var headers = new Dictionary<string, string>();
        if (token?.Invoke() is { Length: > 0 } bearer) headers.Add("Authorization", $"Bearer {bearer}");
        return new HttpClientTransport(new() { Endpoint = new Uri(endpoint), AdditionalHeaders = headers, OAuth = oauth });
    });

    public static Client Local(string command, params string[] arguments) => new(() =>
        new StdioClientTransport(new() { Command = command, Arguments = arguments, Name = command }));

    public bool Connected => connection is not null;
    public Client WithTimeout(TimeSpan value)
    {
        if (value <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(value));
        timeout = value;
        return this;
    }

    public async Task<McpClient> Connect(CancellationToken cancellationToken = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        await connectionLock.WaitAsync(deadline.Token);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (connection is not null) return connection;
            var candidate = transport();
            try { return connection = await McpClient.CreateAsync(candidate, cancellationToken: deadline.Token); }
            catch
            {
                if (candidate is IAsyncDisposable asyncDisposable) await asyncDisposable.DisposeAsync();
                else if (candidate is IDisposable disposable) disposable.Dispose();
                throw;
            }
        }
        finally { connectionLock.Release(); }
    }

    public async Task Disconnect()
    {
        await connectionLock.WaitAsync();
        try
        {
            if (connection is { } current) { connection = null; await current.DisposeAsync(); }
        }
        finally { connectionLock.Release(); }
    }

    public Task<IList<McpClientTool>> Tools(CancellationToken cancellationToken = default) => Run((c, ct) => c.ListToolsAsync(cancellationToken: ct).AsTask(), cancellationToken);
    public Task<IList<McpClientPrompt>> Prompts(CancellationToken cancellationToken = default) => Run((c, ct) => c.ListPromptsAsync(cancellationToken: ct).AsTask(), cancellationToken);
    public Task<IList<McpClientResource>> Resources(CancellationToken cancellationToken = default) => Run((c, ct) => c.ListResourcesAsync(cancellationToken: ct).AsTask(), cancellationToken);
    public Task<IList<McpClientResourceTemplate>> ResourceTemplates(CancellationToken cancellationToken = default) => Run((c, ct) => c.ListResourceTemplatesAsync(cancellationToken: ct).AsTask(), cancellationToken);
    public Task<CallToolResult> CallTool(string name, IReadOnlyDictionary<string, object?>? arguments = null, CancellationToken cancellationToken = default) =>
        Run((c, ct) => c.CallToolAsync(name, arguments, cancellationToken: ct).AsTask(), cancellationToken);
    public Task<GetPromptResult> GetPrompt(string name, IReadOnlyDictionary<string, object?>? arguments = null, CancellationToken cancellationToken = default) =>
        Run((c, ct) => c.GetPromptAsync(name, arguments, cancellationToken: ct).AsTask(), cancellationToken);
    public Task<ReadResourceResult> ReadResource(string uri, CancellationToken cancellationToken = default) =>
        Run((c, ct) => c.ReadResourceAsync(uri, cancellationToken: ct).AsTask(), cancellationToken);

    async Task<T> Run<T>(Func<McpClient, CancellationToken, Task<T>> action, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        return await action(await Connect(deadline.Token), deadline.Token);
    }

    public async ValueTask DisposeAsync()
    {
        await connectionLock.WaitAsync();
        try
        {
            if (disposed) return;
            disposed = true;
            if (connection is { } current) { connection = null; await current.DisposeAsync(); }
        }
        finally { connectionLock.Release(); }
    }
}

internal sealed class NamedClients(McpRegistry registry, IServiceProvider services) : IAsyncDisposable
{
    readonly Dictionary<string, Client> clients = new(StringComparer.Ordinal);
    internal Client Get(string name)
    {
        lock (clients)
        {
            if (clients.TryGetValue(name, out var client)) return client;
            if (!registry.Clients.TryGetValue(name, out var factory)) throw new InvalidOperationException($"Unknown MCP client '{name}'.");
            return clients[name] = factory(services);
        }
    }

    public async ValueTask DisposeAsync()
    {
        List<Exception>? failures = null;
        foreach (var client in clients.Values)
            try { await client.DisposeAsync(); }
            catch (Exception exception) { (failures ??= []).Add(exception); }
        if (failures is not null) throw new AggregateException(failures);
    }
}
