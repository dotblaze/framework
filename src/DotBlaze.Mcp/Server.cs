using System.Reflection;
using DotBlaze.Support;
using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace DotBlaze.Mcp;

/// <summary>A named set of MCP primitives, shared by HTTP and local transports.</summary>
public abstract class Server
{
    public virtual string Name => GetType().Name;
    public virtual string Version => "1.0.0";
    public virtual string? Instructions => null;
    public virtual Type[] Tools => [];
    public virtual Type[] Resources => [];
    public virtual Type[] Prompts => [];
    public virtual Type[] SearchableTools => [];
    public virtual Skill[] Skills => [];
    public virtual TimeSpan CacheTimeToLive => TimeSpan.Zero;
    public virtual CacheScope CacheScope => CacheScope.Private;
    public virtual IDictionary<string, CacheHint> CacheHints => new Dictionary<string, CacheHint>();
    public virtual int MaxToolCalls => 10;
    public virtual int MaxToolOutputBytes => 100_000;

    /// <summary>Customize SDK metadata, icons, app CSP/permissions and protocol handlers for this server.</summary>
    public virtual void Configure(McpServerOptions options) { }

    internal McpServerOptions CreateOptions(IServiceProvider services)
    {
        var options = new McpServerOptions
        {
            ServerInfo = new() { Name = Name, Version = Version }, ServerInstructions = Instructions,
            ToolCollection = new(), ResourceCollection = new(), PromptCollection = new(),
        };
        var permissions = new PrimitivePermissions();
        foreach (var type in Tools)
            foreach (var tool in CreateTools(type, services))
            {
                options.ToolCollection.Add(tool);
                permissions.Tools.Add(tool.ProtocolTool.Name, type);
            }
        foreach (var type in Resources)
            foreach (var method in Methods<McpServerResourceAttribute>(type))
            {
                var resource = McpServerResource.Create(method,
                    r => ActivatorUtilities.CreateInstance(r.Services!, type), new() { Services = services, Name = PrimitiveName(type, method) });
                options.ResourceCollection.Add(resource);
                permissions.Resources.Add((resource, type));
            }
        foreach (var type in Prompts)
            foreach (var method in Methods<McpServerPromptAttribute>(type))
            {
                var prompt = McpServerPrompt.Create(method,
                    r => ActivatorUtilities.CreateInstance(r.Services!, type), new() { Services = services, Name = PrimitiveName(type, method) });
                options.PromptCollection.Add(prompt);
                permissions.Prompts.Add(prompt.ProtocolPrompt.Name, type);
            }
        McpApps.ApplyAppUiAttributes(options.ToolCollection);
        if (options.ResourceCollection.Any(r => r.ProtocolResourceTemplate.MimeType == McpApps.HtmlMimeType))
        {
            options.Capabilities = new() { Extensions = new Dictionary<string, object> { [McpApps.ExtensionId] = System.Text.Json.JsonSerializer.SerializeToElement(new { }) } };
        }
        permissions.Configure(options, this);
        ToolCatalog.Configure(options, this, services);
        Skill.Configure(options, Skills, services);
        Configure(options);
        return options;
    }

    internal static IEnumerable<McpServerTool> CreateTools(Type type, IServiceProvider services) =>
        Methods<McpServerToolAttribute>(type).Select(method => McpServerTool.Create(method,
            r => ActivatorUtilities.CreateInstance(r.Services!, type), new() { Services = services, Name = PrimitiveName(type, method) }));

    static string PrimitiveName(Type type, MethodInfo method)
    {
        var explicitName = method.GetCustomAttribute<McpServerToolAttribute>()?.Name
            ?? method.GetCustomAttribute<McpServerResourceAttribute>()?.Name
            ?? method.GetCustomAttribute<McpServerPromptAttribute>()?.Name;
        if (explicitName is not null) return explicitName;
        var name = method.Name is "Handle" or "HandleAsync" ? type.Name : method.Name;
        foreach (var suffix in new[] { "Async", "Tool", "Resource", "Prompt" })
            if (name.EndsWith(suffix, StringComparison.Ordinal) && name.Length > suffix.Length) name = name[..^suffix.Length];
        return Str.Kebab(name);
    }

    static MethodInfo[] Methods<T>(Type type) where T : Attribute
    {
        if (type.IsAbstract && !type.IsSealed || type.ContainsGenericParameters)
            throw new InvalidOperationException($"MCP primitive {type} must be a concrete type.");
        var methods = type.GetMethods().Where(m => m.IsDefined(typeof(T))).ToArray();
        if (methods.Length == 0) throw new InvalidOperationException($"MCP primitive {type} has no [{typeof(T).Name}] methods.");
        return methods;
    }
}

/// <summary>Optional caller-dependent visibility; checked for both discovery and invocation.</summary>
public interface IConditionalPrimitive
{
    ValueTask<bool> ShouldRegister(ClaimsPrincipal? user, CancellationToken cancellationToken = default);
}

public sealed record CacheHint(TimeSpan TimeToLive, CacheScope Scope = CacheScope.Private);
