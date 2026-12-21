using ModelContextProtocol.Server;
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
        services.AddAuthorization();
        services.AddMcpServer().AddAuthorizationFilters().WithHttpTransport(options =>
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
                target.Filters = Merge(target.Filters, source.Filters);
                target.RequestHandlers = source.RequestHandlers;
                return Task.CompletedTask;
            };
        });
    }

    /// <summary>The application's own filters (AddMcpServer().WithRequestFilters, authorization) run before the server's.</summary>
    static McpServerFilters Merge(McpServerFilters outer, McpServerFilters inner)
    {
        First(outer.Message.IncomingFilters, inner.Message.IncomingFilters);
        First(outer.Message.OutgoingFilters, inner.Message.OutgoingFilters);
        First(outer.Request.ListToolsFilters, inner.Request.ListToolsFilters);
        First(outer.Request.CallToolFilters, inner.Request.CallToolFilters);
        First(outer.Request.CallToolWithAlternateFilters, inner.Request.CallToolWithAlternateFilters);
        First(outer.Request.ListPromptsFilters, inner.Request.ListPromptsFilters);
        First(outer.Request.GetPromptFilters, inner.Request.GetPromptFilters);
        First(outer.Request.ListResourcesFilters, inner.Request.ListResourcesFilters);
        First(outer.Request.ListResourceTemplatesFilters, inner.Request.ListResourceTemplatesFilters);
        First(outer.Request.ReadResourceFilters, inner.Request.ReadResourceFilters);
        First(outer.Request.CompleteFilters, inner.Request.CompleteFilters);
        First(outer.Request.SubscribeToResourcesFilters, inner.Request.SubscribeToResourcesFilters);
        First(outer.Request.UnsubscribeFromResourcesFilters, inner.Request.UnsubscribeFromResourcesFilters);
        First(outer.Request.SetLoggingLevelFilters, inner.Request.SetLoggingLevelFilters);
        return inner;

        static void First<T>(IList<T> outer, IList<T> inner)
        {
            for (var i = 0; i < outer.Count; i++) inner.Insert(i, outer[i]);
        }
    }
}
