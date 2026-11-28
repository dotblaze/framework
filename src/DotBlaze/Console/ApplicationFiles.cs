using System.Xml.Linq;

namespace DotBlaze;

// Shared project namespace and path boundaries for publishing and package generators.
internal static class ApplicationFiles
{
    internal static string Destination(string root, string relative)
    {
        var parts = relative.Replace('\\', '/').Split('/');
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || parts.Any(p => p is "" or "." or ".." || p.Contains(':') || p.EndsWith('.') || p.EndsWith(' ')))
            throw new InvalidOperationException($"Publish destination '{relative}' must be a relative file path without traversal.");
        root = Path.GetFullPath(root);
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

    internal static string RootNamespace(string root)
    {
        var projects = Directory.GetFiles(root, "*.csproj");
        if (projects.Length != 1) throw new InvalidOperationException("Generating files requires exactly one .csproj in the application root.");
        var project = XDocument.Load(projects[0]);
        var ns = project.Descendants().LastOrDefault(e => e.Name.LocalName == "RootNamespace")?.Value.Trim()
            ?? Path.GetFileNameWithoutExtension(projects[0]).Replace('-', '_');
        if (!System.Text.RegularExpressions.Regex.IsMatch(ns, @"^@?[\p{L}_][\p{L}\p{Nd}_]*(\.@?[\p{L}_][\p{L}\p{Nd}_]*)*$"))
            throw new InvalidOperationException("Set a literal C# RootNamespace in the application's .csproj before publishing templates.");
        return ns;
    }
}
