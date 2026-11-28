using System.Net;
using DotBlaze;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Xunit;

namespace DotBlaze.Tests;

public class TrustMiddlewareTest
{
    static (ServiceProvider Services, RequestDelegate Pipeline) Build(string environment = "Production", string? url = "https://app.example.test",
        Action<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>? proxies = null, Action<TrustHostsOptions>? hosts = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["app:url"] = url }).Build());
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = environment });
        services.AddTrustProxies(proxies);
        services.AddTrustHosts(hosts);
        var provider = services.BuildServiceProvider();
        var builder = new ApplicationBuilder(provider);
        Action<IApplicationBuilder> configure = app => app.Run(c => c.Response.WriteAsync($"{c.Request.Scheme}://{c.Request.Host}{c.Request.PathBase}|{c.Connection.RemoteIpAddress}"));
        foreach (var filter in provider.GetServices<IStartupFilter>().Reverse()) configure = filter.Configure(configure);
        configure(builder);
        return (provider, builder.Build());
    }

    static DefaultHttpContext Request(IServiceProvider services, string host = "app.example.test", string peer = "10.0.0.1")
    {
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Scheme = "http";
        context.Request.Host = new HostString(host);
        context.Connection.RemoteIpAddress = IPAddress.Parse(peer);
        context.Response.Body = new MemoryStream();
        return context;
    }

    [Theory]
    [InlineData("app.example.test", 200)]
    [InlineData("APP.EXAMPLE.TEST:443", 200)]
    [InlineData("sub.app.example.test", 200)]
    [InlineData("app.example.test.attacker.test", 400)]
    [InlineData("attacker.test", 400)]
    [InlineData("", 400)]
    public async Task Production_hosts_come_from_app_url(string host, int status)
    {
        var (services, pipeline) = Build();
        using (services) { var context = Request(services, host); await pipeline(context); Assert.Equal(status, context.Response.StatusCode); }
    }

    [Fact]
    public async Task Exact_hosts_and_explicit_testing_hosts_are_enforced()
    {
        var (services, pipeline) = Build(hosts: o => o.Subdomains = false);
        using (services) { var context = Request(services, "sub.app.example.test"); await pipeline(context); Assert.Equal(400, context.Response.StatusCode); }
        (services, pipeline) = Build("Testing", hosts: o => o.Hosts = ["test.example"]);
        using (services) { var context = Request(services); await pipeline(context); Assert.Equal(400, context.Response.StatusCode); }
        Assert.Throws<InvalidOperationException>(() => Build(url: null));
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public async Task Local_defaults_do_not_require_app_url(string environment)
    {
        var (services, pipeline) = Build(environment, url: null);
        using (services) { var context = Request(services, "localhost"); await pipeline(context); Assert.Equal(200, context.Response.StatusCode); }
    }

    [Fact]
    public async Task Trusted_proxy_headers_are_applied_before_host_validation()
    {
        var (services, pipeline) = Build(proxies: o => o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("10.0.0.0/24")));
        using (services)
        {
            var context = Request(services, "internal.proxy");
            context.Request.Headers["X-Forwarded-Host"] = "app.example.test";
            context.Request.Headers["X-Forwarded-Proto"] = "https";
            context.Request.Headers["X-Forwarded-For"] = "203.0.113.9";
            context.Request.Headers["X-Forwarded-Prefix"] = "/base";
            await pipeline(context);
            Assert.Equal(200, context.Response.StatusCode);
            Assert.Equal("https", context.Request.Scheme);
            Assert.Equal("/base", context.Request.PathBase.Value);
            Assert.Equal(IPAddress.Parse("203.0.113.9"), context.Connection.RemoteIpAddress);
            var poisoned = Request(services);
            poisoned.Request.Headers["X-Forwarded-Host"] = "attacker.test";
            await pipeline(poisoned);
            Assert.Equal(400, poisoned.Response.StatusCode);
        }
    }

    [Theory]
    [InlineData(false, "10.0.0.1")]
    [InlineData(true, "203.0.113.5")]
    public async Task Unknown_proxies_cannot_change_request_identity(bool configured, string peer)
    {
        var (services, pipeline) = Build(proxies: o => { if (configured) o.KnownProxies.Add(IPAddress.Parse("10.0.0.1")); });
        using (services)
        {
            var context = Request(services, peer: peer);
            context.Request.Headers["X-Forwarded-Host"] = "attacker.test";
            context.Request.Headers["X-Forwarded-Proto"] = "https";
            context.Request.Headers["X-Forwarded-For"] = "192.0.2.1";
            await pipeline(context);
            Assert.Equal(200, context.Response.StatusCode);
            Assert.Equal("app.example.test", context.Request.Host.Value);
            Assert.Equal("http", context.Request.Scheme);
            Assert.Equal(IPAddress.Parse(peer), context.Connection.RemoteIpAddress);
        }
    }
}
