using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace DotBlaze;

public sealed class TrustHostsOptions
{
    /// <summary>Host names or *.example.com patterns, without schemes or ports. Empty uses app.url.</summary>
    public IList<string> Hosts { get; set; } = [];
    /// <summary>Also trust subdomains of app.url, like Laravel. Set false for an exact host match.</summary>
    public bool Subdomains { get; set; } = true;
}

/// <summary>Global host validation after TrustProxies. Like Laravel, defaults are skipped in Development and Testing.</summary>
public sealed class TrustHosts(IConfiguration config, IHostEnvironment env, IOptions<TrustHostsOptions> options) : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        var hosts = options.Value.Hosts.ToList();
        if (hosts.Count == 0)
        {
            if (env.IsDevelopment() || env.IsEnvironment("Testing")) { next(app); return; }
            if (!Uri.TryCreate(config["app:url"], UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
                throw new InvalidOperationException("TrustHosts requires an absolute app.url in production, or explicitly configured Hosts.");
            hosts.Add(url.IdnHost);
            if (options.Value.Subdomains && Uri.CheckHostName(url.IdnHost) == UriHostNameType.Dns)
                hosts.Add("*." + url.IdnHost);
        }
        if (hosts.Any(h => string.IsNullOrWhiteSpace(h) || h == "*"))
            throw new InvalidOperationException("TrustHosts requires explicit host names; a catch-all would disable host validation.");
        var patterns = hosts.Select(h => new StringSegment(h)).ToList();
        app.Use(async (context, forward) =>
        {
            if (!context.Request.Host.HasValue || !HostString.MatchesAny(context.Request.Host.Value, patterns))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
            await forward(context);
        });
        next(app);
    };
}

public static class TrustHostsExtensions
{
    /// <summary>Install after AddTrustProxies. Explicit Hosts are checked even in Development and Testing.</summary>
    public static IServiceCollection AddTrustHosts(this IServiceCollection services, Action<TrustHostsOptions>? configure = null)
    {
        services.AddOptions<TrustHostsOptions>();
        if (configure is not null) services.Configure(configure);
        services.AddTransient<IStartupFilter, TrustHosts>();
        return services;
    }
}
