using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ModelContextProtocol.AspNetCore;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.Mcp;

public sealed class McpServiceProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config)
    {
        services.TryAddSingleton<McpRegistry>();
        services.TryAddScoped<NamedClients>();
        services.AddHttpContextAccessor();
        services.AddMcpServer().WithHttpTransport(options =>
        {
            options.SessionMode = HttpServerSessionMode.Stateless;
            options.ConfigureSessionOptions = (context, target, ct) =>
            {
                var type = context.GetEndpoint()?.Metadata.GetMetadata<Mcp.ServerType>()?.Type
                    ?? throw new InvalidOperationException("MCP server endpoint has no definition.");
                var source = Mcp.Options(type, context.RequestServices);
                target.ServerInfo = source.ServerInfo;
                target.ServerInstructions = source.ServerInstructions;
                target.Capabilities = source.Capabilities;
                target.ToolCollection = source.ToolCollection;
                target.ResourceCollection = source.ResourceCollection;
                target.PromptCollection = source.PromptCollection;
                target.Handlers = source.Handlers;
                target.Filters = source.Filters;
                target.RequestHandlers = source.RequestHandlers;
                return Task.CompletedTask;
            };
        });
    }
}
