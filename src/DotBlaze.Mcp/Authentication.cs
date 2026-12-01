using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.AspNetCore.Authentication;
using ModelContextProtocol.Authentication;

namespace DotBlaze.Mcp;

/// <summary>MCP discovery/challenge support layered over an application's OAuth bearer scheme.</summary>
public static class McpAuthentication
{
    public const string Scheme = "DotBlaze.Mcp";
    public const string Policy = "DotBlaze.Mcp.Use";

    /// <summary>The bearer scheme must validate issuer, audience, signature and lifetime. No authorization server is embedded.</summary>
    public static IServiceCollection AddMcpOAuth(this IServiceCollection services, Uri resource, Uri authorizationServer, string bearerScheme = "Bearer")
    {
        ValidateSecureUri(resource, nameof(resource));
        ValidateSecureUri(authorizationServer, nameof(authorizationServer));
        services.AddAuthentication().AddMcp(Scheme, "MCP OAuth", options =>
        {
            options.ForwardAuthenticate = bearerScheme;
            options.ResourceMetadata = new ProtectedResourceMetadata
            {
                Resource = resource.AbsoluteUri,
                AuthorizationServers = [authorizationServer.AbsoluteUri],
                ScopesSupported = ["mcp:use"],
            };
        });
        services.AddAuthorization(options => options.AddPolicy(Policy, policy =>
            policy.AddAuthenticationSchemes(Scheme).RequireAuthenticatedUser().RequireAssertion(context =>
                context.User.FindAll("scope").Concat(context.User.FindAll("scp"))
                    .Any(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("mcp:use", StringComparer.Ordinal)))));
        return services;
    }

    public static McpEndpoint RequireOAuth(this McpEndpoint endpoint)
    {
        endpoint.RequireAuthorization(Policy);
        return endpoint;
    }

    internal static void ValidateSecureUri(Uri uri, string name)
    {
        if (!uri.IsAbsoluteUri || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 ||
            uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback))
            throw new ArgumentException("Use HTTPS, or HTTP on loopback for local development.", name);
    }
}
