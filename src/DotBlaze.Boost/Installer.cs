using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace DotBlaze.Boost;

/// <summary>A coding agent: where it reads instructions, skills, and MCP servers of a project.</summary>
/// <param name="Name">The name for <c>--agents</c>.</param>
/// <param name="Guidelines">Its instructions file.</param>
/// <param name="Skills">Its folder of skills.</param>
/// <param name="Mcp">Its MCP configuration file; JSON, or TOML for Codex.</param>
/// <param name="ServersKey">The key of the servers in that JSON file.</param>
/// <param name="Detect">A project that has one of these uses the agent.</param>
internal sealed record Agent(string Name, string Guidelines, string Skills, string Mcp, string ServersKey, string[] Detect)
{
    public static readonly Agent[] All =
    [
        new("claude_code", "CLAUDE.md", ".claude/skills", ".mcp.json", "mcpServers", [".claude", "CLAUDE.md"]),
        new("codex", "AGENTS.md", ".agents/skills", ".codex/config.toml", "", [".codex"]),
        new("cursor", "AGENTS.md", ".cursor/skills", ".cursor/mcp.json", "mcpServers", [".cursor"]),
        new("copilot", "AGENTS.md", ".github/skills", ".vscode/mcp.json", "servers", [".github/copilot-instructions.md", ".vscode/mcp.json"]),
        new("gemini", "GEMINI.md", ".gemini/skills", ".gemini/settings.json", "mcpServers", [".gemini", "GEMINI.md"]),
    ];
}

/// <summary>What was chosen with boost:install, in boost.json, so that boost:update repeats it.</summary>
internal sealed record BoostChoice(string[] Agents, bool Guidelines, bool Skills, bool Mcp);

internal sealed partial class Installer(string root, AppAssembly app, bool rules)
{
    const string Start = "<dotblaze-boost-guidelines>", End = "</dotblaze-boost-guidelines>";
    static readonly string[] Command = ["run", "--no-build", "--no-launch-profile", "--", "mcp:start", BoostServer.Id];
    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string FrameworkVersion => VersionOf(typeof(Application).Assembly);
    public static string VersionOf(Assembly assembly) => assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? assembly.GetName().Version?.ToString(3) ?? "";

    string At(string path) => Path.Combine(root, path);

    public static BoostChoice? Load(string root) => File.Exists(Path.Combine(root, "boost.json")) ? JsonSerializer.Deserialize<BoostChoice>(File.ReadAllText(Path.Combine(root, "boost.json")), JsonSerializerOptions.Web) : null;

    /// <returns>The files written. Throws <see cref="JsonException"/> for a configuration file that cannot be read.</returns>
    public List<string> Install(BoostChoice choice)
    {
        var agents = Agent.All.Where(a => choice.Agents.Contains(a.Name)).ToList();
        var written = new List<string>();
        // The files of others first: one that cannot be read stops everything before anything has changed.
        var configurations = choice.Mcp ? agents.Select(a => (a.Mcp, Text: Configuration(a))).ToList() : [];
        foreach (var (path, text) in configurations) Write(path, text);
        if (choice.Guidelines) foreach (var path in agents.Select(a => a.Guidelines).Distinct()) Write(path, WithGuidelines(path));
        if (choice.Skills)
            foreach (var (path, bytes) in Skills())
                foreach (var folder in agents.Select(a => a.Skills).Distinct()) Write($"{folder}/{path}", bytes);
        if (rules) RuleTools.WriteIndex(At(".ai/rules"));
        Write("boost.json", JsonSerializer.Serialize(choice, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }) + "\n");
        return written;

        void Write(string path, object content)
        {
            var bytes = content as byte[] ?? Encoding.UTF8.GetBytes((string)content);
            Directory.CreateDirectory(Path.GetDirectoryName(At(path))!);
            if (File.Exists(At(path)) && File.ReadAllBytes(At(path)).AsSpan().SequenceEqual(bytes)) return;
            File.WriteAllBytes(At(path), bytes);
            written.Add(path);
        }
    }

    // ---- guidelines ----

    /// <summary>Texts of the installed packages by file name; a file of the application in .ai/guidelines adds one or replaces it.</summary>
    internal SortedDictionary<string, string> Guidelines()
    {
        var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, bytes) in Embedded("boost/guidelines/")) if (Applies(Path.GetFileNameWithoutExtension(name))) found[name] = Encoding.UTF8.GetString(bytes);
        if (!rules) found.Remove("project-rules.md");
        if (Directory.Exists(At(".ai/guidelines")))
            foreach (var file in Directory.EnumerateFiles(At(".ai/guidelines"), "*.md", SearchOption.AllDirectories))
                found[Path.GetRelativePath(At(".ai/guidelines"), file).Replace('\\', '/')] = File.ReadAllText(file);
        return found;
    }

    string WithGuidelines(string path)
    {
        // core first; it introduces the others.
        var texts = Guidelines().OrderBy(g => g.Key != "core.md").Select(g => g.Value.ReplaceLineEndings("\n").Trim());
        var block = $"{Start}\n{string.Join("\n\n", texts)}\n{End}";
        var existing = File.Exists(At(path)) ? File.ReadAllText(At(path)).ReplaceLineEndings("\n") : "";
        var (from, to) = (existing.IndexOf(Start, StringComparison.Ordinal), existing.IndexOf(End, StringComparison.Ordinal));
        if (from >= 0 && to > from) return existing[..from] + block + existing[(to + End.Length)..];
        return (existing.Trim().Length == 0 ? "" : existing.TrimEnd() + "\n\n") + block + "\n";
    }

    // ---- skills ----

    internal SortedDictionary<string, byte[]> Skills()
    {
        var found = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var (name, bytes) in Embedded("boost/skills/")) if (Applies(name.Split('/')[0])) found[name] = bytes;
        if (!rules) foreach (var name in found.Keys.Where(k => k.StartsWith("infer-conventions/", StringComparison.Ordinal)).ToList()) found.Remove(name);
        if (Directory.Exists(At(".ai/skills")))
            foreach (var folder in Directory.EnumerateDirectories(At(".ai/skills")))
            {
                // The application's version replaces the whole skill, not single files.
                var skill = Path.GetFileName(folder);
                foreach (var name in found.Keys.Where(k => k.StartsWith(skill + "/", StringComparison.Ordinal)).ToList()) found.Remove(name);
                foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) found[$"{skill}/{Path.GetRelativePath(folder, file).Replace('\\', '/')}"] = File.ReadAllBytes(file);
            }
        return found;
    }

    /// <summary>Own texts named after a package are only for applications that have it.</summary>
    bool Applies(string name)
    {
        var package = name.Split('-')[0] switch { "panel" => "DotBlaze.Panel", "dusk" => "DotBlaze.Dusk", "pennant" => "DotBlaze.Pennant", _ => null };
        if (package is null || app.Assemblies.Any(a => a.GetName().Name == package)) return true;
        // Dusk belongs in the test project, beside the application.
        return Directory.GetParent(root) is { } parent && parent.EnumerateDirectories().SelectMany(d => { try { return d.GetFiles("*.csproj"); } catch (UnauthorizedAccessException) { return []; } })
            .Any(f => Regex.IsMatch(File.ReadAllText(f.FullName), $@"{Regex.Escape(package)}(""|\.csproj)"));
    }

    /// <summary>Files under <paramref name="prefix"/> in this package and in every other installed one, by their name after it.</summary>
    IEnumerable<(string Name, byte[] Bytes)> Embedded(string prefix)
    {
        foreach (var assembly in app.Assemblies.Append(typeof(Installer).Assembly).Distinct().OrderBy(a => a != typeof(Installer).Assembly))
            foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)))
            {
                using var stream = assembly.GetManifestResourceStream(name)!;
                var bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
                yield return (name[prefix.Length..], bytes);
            }
    }

    // ---- MCP ----

    string Configuration(Agent agent)
    {
        var text = File.Exists(At(agent.Mcp)) ? File.ReadAllText(At(agent.Mcp)) : "";
        if (agent.Mcp.EndsWith(".toml", StringComparison.Ordinal))
        {
            var header = $"[mcp_servers.{BoostServer.Id}]";
            return text.Contains(header, StringComparison.Ordinal) ? text
                : (text.Trim().Length == 0 ? "" : text.TrimEnd() + "\n\n") + $"{header}\ncommand = \"dotnet\"\nargs = [{string.Join(", ", Command.Select(c => $"\"{c}\""))}]\n";
        }
        JsonObject json;
        try { json = text.Trim().Length == 0 ? [] : JsonNode.Parse(text) as JsonObject ?? throw new JsonException("not an object"); }
        catch (JsonException e) { throw new JsonException($"{agent.Mcp} could not be read ({e.Message}). Comments are not supported, because they would be lost."); }
        if (json[agent.ServersKey] is not JsonObject servers) json[agent.ServersKey] = servers = [];
        servers[BoostServer.Id] = new JsonObject { ["command"] = "dotnet", ["args"] = new JsonArray([.. Command.Select(c => (JsonNode)c)]) };
        return json.ToJsonString(Indented) + "\n";
    }
}

internal sealed class InstallCommand(IHostEnvironment environment, AppAssembly app, IConfiguration config) : Command
{
    public override string Signature => "boost:install {--agents= : claude_code, codex, cursor, copilot, gemini} {--no-guidelines} {--no-skills} {--no-mcp}";
    public override string Description => "Set up coding agents for this application: MCP server, guidelines, and skills";

    public override Task<int> Handle()
    {
        var root = environment.ContentRootPath;
        var agents = Option("agents")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            ?? Agent.All.Where(a => a.Detect.Any(p => Path.Exists(Path.Combine(root, p)))).Select(a => a.Name).ToArray();
        if (agents.Length == 0) { Error($"No agent was found in this project. Name them: --agents={string.Join(",", Agent.All.Select(a => a.Name))}"); return Task.FromResult(1); }
        if (agents.FirstOrDefault(a => Agent.All.All(k => k.Name != a)) is { } unknown) { Error($"Unknown agent '{unknown}'. Choose from {string.Join(", ", Agent.All.Select(a => a.Name))}."); return Task.FromResult(1); }
        return Task.FromResult(Run(this, new BoostChoice(agents, !Flag("no-guidelines"), !Flag("no-skills"), !Flag("no-mcp")), root, app, config));
    }

    internal static int Run(Command command, BoostChoice choice, string root, AppAssembly app, IConfiguration config)
    {
        try
        {
            var written = new Installer(root, app, config.GetValue("boost:rules", true)).Install(choice);
            foreach (var path in written) command.Line($"  Wrote {path}");
            command.Line(written.Count == 0 ? "Everything is up to date." : $"Ready for {string.Join(", ", choice.Agents)}. Build the application before the agent starts the MCP server.");
            return 0;
        }
        catch (JsonException e) { command.Line(e.Message); return 1; }
    }
}

internal sealed class UpdateCommand(IHostEnvironment environment, AppAssembly app, IConfiguration config) : Command
{
    public override string Signature => "boost:update";
    public override string Description => "Write the guidelines and skills of the installed package versions again";

    public override Task<int> Handle()
    {
        BoostChoice? choice;
        try { choice = Installer.Load(environment.ContentRootPath); }
        catch (JsonException) { Error("boost.json could not be read. Run boost:install again."); return Task.FromResult(1); }
        if (choice?.Agents is null) { Error("Run boost:install first."); return Task.FromResult(1); }
        return Task.FromResult(InstallCommand.Run(this, choice, environment.ContentRootPath, app, config));
    }
}
