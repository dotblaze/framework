using System.Text;
using System.Xml.Linq;

namespace DotBlaze;

internal sealed record PublishableResource(Type Provider, string Resource, string Destination, string[] Tags);

internal sealed class VendorPublishCommand(IEnumerable<PublishableResource> resources, IHostEnvironment env) : Command
{
    public override string Signature => "vendor:publish {--provider= : Full provider type name} {--package= : Package assembly name} {--tag= : Resource tag} {--all : Publish all resources} {--force : Overwrite existing files}";
    public override string Description => "Publish package resources (without filters, list available resources)";

    public override async Task<int> Handle()
    {
        var all = resources.OrderBy(r => r.Provider.FullName, StringComparer.Ordinal).ThenBy(r => r.Destination, StringComparer.Ordinal).ToArray();
        var filtered = Option("provider") is not null || Option("package") is not null || Option("tag") is not null;
        if (Flag("all") && filtered) { Error("Use --all or provider/package/tag filters, not both."); return 1; }
        if (!filtered && !Flag("all"))
        {
            foreach (var r in all) Line($"{r.Provider.FullName} [{r.Provider.Assembly.GetName().Name}] [{string.Join(", ", r.Tags)}] -> {r.Destination}");
            Line("Select --provider, --package, --tag, or --all to publish. Existing files are skipped unless --force is given.");
            return 0;
        }
        var selected = all.Where(r => (Option("provider") is not { } provider || r.Provider.FullName == provider)
            && (Option("package") is not { } package || r.Provider.Assembly.GetName().Name == package)
            && (Option("tag") is not { } tag || r.Tags.Contains(tag, StringComparer.Ordinal))).DistinctBy(r => (r.Provider, r.Resource, r.Destination)).ToArray();
        if (selected.Length == 0) { Error("No publishable resources match the selected provider/package/tag."); return 1; }

        try
        {
            // Validate every source and destination before writing any file.
            var paths = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            var files = new List<(string Path, byte[] Bytes)>();
            foreach (var r in selected)
            {
                var path = Destination(r.Destination);
                if (!paths.Add(path)) throw new InvalidOperationException($"Multiple resources publish to '{r.Destination}'. Narrow the filters.");
                var resourceName = r.Provider.Assembly.GetManifestResourceNames().SingleOrDefault(n => n.Replace('\\', '/') == r.Resource.Replace('\\', '/'))
                    ?? throw new InvalidOperationException($"Embedded resource '{r.Resource}' is missing from {r.Provider.Assembly.GetName().Name}.");
                using var source = r.Provider.Assembly.GetManifestResourceStream(resourceName)!;
                using var bytes = new MemoryStream();
                await source.CopyToAsync(bytes, Stopping);
                var content = bytes.ToArray();
                if (r.Resource.EndsWith(".stub", StringComparison.Ordinal))
                    content = Encoding.UTF8.GetBytes(new UTF8Encoding(false, true).GetString(content).Replace("{{RootNamespace}}", RootNamespace()));
                files.Add((path, content));
            }
            foreach (var (path, bytes) in files)
            {
                if (File.Exists(path) && !Flag("force")) { Line($"Skipped: {Path.GetRelativePath(env.ContentRootPath, path)} (already exists)"); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                // Stage beside the destination: --force never truncates an existing file if writing fails.
                var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    await File.WriteAllBytesAsync(temporary, bytes, Stopping);
                    File.Move(temporary, path, overwrite: Flag("force"));
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
                Info($"Published: {Path.GetRelativePath(env.ContentRootPath, path)}");
            }
            Info("Rebuild the application to load published C# configuration or views.");
            return 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.Xml.XmlException)
        {
            Error(e.Message);
            return 1;
        }
    }

    string Destination(string relative)
    {
        var parts = relative.Replace('\\', '/').Split('/');
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || parts.Any(p => p is "" or "." or ".." || p.Contains(':') || p.EndsWith('.') || p.EndsWith(' ')))
            throw new InvalidOperationException($"Publish destination '{relative}' must be a relative file path without traversal.");
        var root = Path.GetFullPath(env.ContentRootPath);
        var path = root;
        foreach (var part in parts)
        {
            path = Path.Combine(path, part);
            if (File.Exists(path) || Directory.Exists(path) || new FileInfo(path).LinkTarget is not null)
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException($"Publish destination '{relative}' crosses a symbolic link or junction.");
            }
        }
        if (Directory.Exists(path)) throw new InvalidOperationException($"Publish destination '{relative}' is a directory.");
        return path;
    }

    string RootNamespace()
    {
        var projects = Directory.GetFiles(env.ContentRootPath, "*.csproj");
        if (projects.Length != 1) throw new InvalidOperationException("Publishing templates requires exactly one .csproj in the application root.");
        var project = XDocument.Load(projects[0]);
        var ns = project.Descendants().LastOrDefault(e => e.Name.LocalName == "RootNamespace")?.Value.Trim()
            ?? Path.GetFileNameWithoutExtension(projects[0]).Replace('-', '_');
        if (!System.Text.RegularExpressions.Regex.IsMatch(ns, @"^@?[\p{L}_][\p{L}\p{Nd}_]*(\.@?[\p{L}_][\p{L}\p{Nd}_]*)*$"))
            throw new InvalidOperationException("Set a literal C# RootNamespace in the application's .csproj before publishing templates.");
        return ns;
    }
}
