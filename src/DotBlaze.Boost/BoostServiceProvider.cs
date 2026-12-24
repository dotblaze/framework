using DotBlaze.Mcp;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.Boost;

/// <summary>Only works in the Development environment: it shows data, logs, and settings of the application.</summary>
public sealed class BoostServiceProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config)
    {
        MergeConfig(config, "boost", new { enabled = true, browser_logs = true, rules = true });
        services.AddSingleton<BoostLogs>();
        services.AddSingleton<ILoggerProvider, BoostLoggerProvider>();
        services.AddSingleton<IStartupFilter, BrowserLogs>();
    }

    public override void Boot(WebApplication app)
    {
        if (IsEnabled(app.Environment, app.Configuration)) Mcp.Mcp.Local<BoostServer>(BoostServer.Id);
    }

    internal static bool IsEnabled(IHostEnvironment environment, IConfiguration config) => environment.IsDevelopment() && config.GetValue("boost:enabled", true);
}

/// <summary>The MCP server that coding agents start with <c>mcp:start dotblaze-boost</c>.</summary>
public sealed class BoostServer : Server
{
    public const string Id = "dotblaze-boost";
    public override string Name => Id;
    public override string Version => Installer.FrameworkVersion;
    public override string Instructions => "Tools for working on this DotBlaze application. DotBlaze is a Laravel-like framework for .NET; use search-docs before you write code against its APIs.";
    public override Type[] Tools => Facade.Resolve<IConfiguration>().GetValue("boost:rules", true) ? [typeof(ApplicationTools), typeof(DatabaseTools), typeof(LogTools), typeof(DocsTools), typeof(RuleTools)]
        : [typeof(ApplicationTools), typeof(DatabaseTools), typeof(LogTools), typeof(DocsTools)];
}
