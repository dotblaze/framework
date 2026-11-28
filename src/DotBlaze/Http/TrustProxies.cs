using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;

namespace DotBlaze;

/// <summary>
/// Global proxy middleware, registered with <c>services.AddTrustProxies(...)</c> in a provider's Register method.
/// Runs before routing, authentication, URL generation, and host validation. No proxies are trusted by default.
/// </summary>
public sealed class TrustProxies(IOptions<ForwardedHeadersOptions> options) : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        // ASP.NET treats empty trust lists as trust-all; DotBlaze treats them as trust-none.
        if (options.Value.KnownProxies.Count > 0 || options.Value.KnownIPNetworks.Count > 0)
            app.UseForwardedHeaders(options.Value);
        next(app);
    };
}

public static class TrustProxiesExtensions
{
    /// <summary>
    /// Install before AddTrustHosts. Configure KnownProxies / KnownIPNetworks for your proxy IPs or CIDRs,
    /// and ForwardLimit for the number of trusted hops. Headers from other peers are ignored.
    /// </summary>
    public static IServiceCollection AddTrustProxies(this IServiceCollection services, Action<ForwardedHeadersOptions>? configure = null)
    {
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
                | ForwardedHeaders.XForwardedHost | ForwardedHeaders.XForwardedPrefix;
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            configure?.Invoke(options);
        });
        services.AddTransient<IStartupFilter, TrustProxies>();
        return services;
    }
}
