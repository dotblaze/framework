using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Skills;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace DotBlaze.Mcp;

/// <summary>An application-owned skill directory. Hidden entries and links are never served.</summary>
public class Skill(string path)
{
    public string Path { get; } = path;
    public virtual string? Uri => null;
    public virtual ValueTask<bool> ShouldRegister(ClaimsPrincipal? user, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

    internal McpServerSkillPackage Load(IServiceProvider services)
    {
        var root = System.IO.Path.GetFullPath(Path, services.GetRequiredService<IHostEnvironment>().ContentRootPath);
        var files = new List<McpServerSkillFile>();
        long bytes = 0;
        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("A skill directory cannot be a link.");
        Visit(root);
        return McpServerSkillPackage.Create(files, new() { Uri = Uri });

        void Visit(string directory)
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(directory).Order(StringComparer.Ordinal))
            {
                var attributes = File.GetAttributes(entry);
                if (System.IO.Path.GetFileName(entry).StartsWith('.') || (attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) != 0) continue;
                if ((attributes & FileAttributes.Directory) != 0) { Visit(entry); continue; }
                if (files.Count == 512) throw new InvalidOperationException("A skill may contain at most 512 files.");
                using var stream = File.OpenRead(entry);
                if (stream.Length > 16 * 1024 * 1024 - bytes) throw new InvalidOperationException("A skill may contain at most 16 MiB.");
                var content = new byte[stream.Length];
                stream.ReadExactly(content);
                bytes += content.Length;
                files.Add(new() { Path = System.IO.Path.GetRelativePath(root, entry).Replace('\\', '/'), Content = content });
            }
        }
    }

    internal static void Configure(McpServerOptions options, Skill[] skills, IServiceProvider services)
    {
        if (skills.Length == 0) return;
        var packages = skills.Select(skill => (Definition: skill, Package: skill.Load(services))).ToArray();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in packages)
        {
            if (!ids.Add(item.Package.Skill.Id)) throw new InvalidOperationException("Duplicate skill URI.");
            foreach (var resource in item.Package.Resources) options.ResourceCollection!.Add(resource);
        }
        options.Capabilities ??= new();
        options.Capabilities.Extensions ??= new Dictionary<string, object>();
        options.Capabilities.Extensions["io.modelcontextprotocol/skills"] = new JsonObject();
        options.RequestHandlers ??= [];
        options.RequestHandlers.Add(new() { Method = "skills/list", Handler = async (r, ct) =>
        {
            if (r.Params?["cursor"] is not null) throw PrimitivePermissions.Unavailable();
            var visible = new List<ModelContextProtocol.Extensions.Skills.Skill>();
            foreach (var item in packages)
                if (await item.Definition.ShouldRegister(r.User, ct)) visible.Add(item.Package.Skill.ProtocolSkill!);
            return JsonSerializer.SerializeToNode(new ListSkillsResult { Skills = visible }, ModelContextProtocol.McpJsonUtilities.DefaultOptions);
        } });
        options.RequestHandlers.Add(new() { Method = "skills/get", Handler = async (r, ct) =>
        {
            var uri = r.Params?["uri"]?.GetValue<string>();
            var item = packages.FirstOrDefault(p => p.Package.Skill.Id == uri);
            if (item.Definition is null || !await item.Definition.ShouldRegister(r.User, ct)) throw PrimitivePermissions.Unavailable();
            return JsonSerializer.SerializeToNode(new GetSkillResult { Skill = item.Package.Skill.ProtocolSkill! }, ModelContextProtocol.McpJsonUtilities.DefaultOptions);
        } });
        options.Filters.Request.ListResourcesFilters.Add(next => async (r, ct) =>
        {
            var result = await next(r, ct);
            foreach (var item in packages)
            {
                var allowed = await item.Definition.ShouldRegister(r.User, ct);
                result.Resources = result.Resources.Where(resource => !item.Package.Resources.Any(p => p.IsMatch(resource.Uri)) ||
                    allowed && item.Package.Skill.Id == resource.Uri).ToList();
            }
            return result;
        });
        options.Filters.Request.ReadResourceFilters.Add(next => async (r, ct) =>
        {
            foreach (var item in packages)
                if (item.Package.Resources.Any(resource => resource.IsMatch(r.Params.Uri)) && !await item.Definition.ShouldRegister(r.User, ct))
                    throw PrimitivePermissions.Unavailable();
            return await next(r, ct);
        });
    }
}
