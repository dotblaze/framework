using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

namespace DotBlaze.Mcp;

/// <summary>Register servers from an application's provider Boot method.</summary>
public static class Mcp
{
    public static McpEndpoint Web<T>(WebApplication app, string path) where T : Server, new()
    {
        if (string.IsNullOrWhiteSpace(path) || !path.StartsWith('/') || path.Contains('{'))
            throw new ArgumentException("MCP endpoints require a literal absolute path.", nameof(path));
        var registry = app.Services.GetRequiredService<McpRegistry>();
        if (!registry.Web.TryAdd(path.TrimEnd('/'), typeof(T))) throw new InvalidOperationException($"MCP endpoint '{path}' is already registered.");
        var endpoint = app.MapMcp(path).WithMetadata(new ServerType(typeof(T)));
        endpoint.Add(builder =>
        {
            var next = builder.RequestDelegate!;
            builder.RequestDelegate = async context =>
            {
                if (context.Request.Headers.TryGetValue("Origin", out var origin) &&
                    (origin.Count != 1 || !Uri.TryCreate(origin[0], UriKind.Absolute, out var uri) ||
                     uri.GetLeftPart(UriPartial.Authority) != $"{context.Request.Scheme}://{context.Request.Host}"))
                { context.Response.StatusCode = StatusCodes.Status403Forbidden; return; }
                await next(context);
            };
        });
        return new(endpoint, app.Services);
    }

    public static void Local<T>(string name) where T : Server, new()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!Facade.Resolve<McpRegistry>().Local.TryAdd(name, typeof(T))) throw new InvalidOperationException($"MCP local server '{name}' is already registered.");
    }

    public static void RegisterClient(string name, Func<IServiceProvider, Client> factory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(factory);
        if (!Facade.Resolve<McpRegistry>().Clients.TryAdd(name, factory)) throw new InvalidOperationException($"MCP client '{name}' is already registered.");
    }

    public static Client Client(string name) => Facade.Resolve<NamedClients>().Get(name);

    internal static McpServerOptions Options(Type type, IServiceProvider services) => ((Server)Activator.CreateInstance(type)!).CreateOptions(services);
    internal sealed record ServerType(Type Type);
}

public sealed class McpEndpoint(IEndpointConventionBuilder endpoints, IServiceProvider services) : IEndpointConventionBuilder
{
    public void Add(Action<EndpointBuilder> convention) => endpoints.Add(convention);

    /// <summary>Apply existing DotBlaze aliases without adding web/api body-transforming middleware.</summary>
    public McpEndpoint Middleware(params string[] names)
    {
        endpoints.Add(endpoint =>
        {
            var registry = services.GetRequiredService<RouteRegistry>();
            var previous = endpoint.Metadata.OfType<RouteMiddlewareMetadata>().LastOrDefault()?.Middleware ?? [];
            endpoint.Metadata.Add(new RouteMiddlewareMetadata([.. previous, .. registry.ResolveMiddleware(names, endpoint.DisplayName ?? "MCP")]));
        });
        return this;
    }
}

internal sealed class McpRegistry
{
    internal Dictionary<string, Func<IServiceProvider, Client>> Clients { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, Type> Web { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal Dictionary<string, Type> Local { get; } = new(StringComparer.Ordinal);
}
