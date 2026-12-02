using System.Text;
using System.Text.RegularExpressions;

namespace DotBlaze;

/// <summary>A package-owned generator discovered like any Command. Declare {name} and {--f|force} in Signature.</summary>
public abstract class GeneratorCommand : Command
{
    /// <summary>Generate a related set of files; validate every destination and conflict before writing any file.</summary>
    protected async Task<int> GenerateFiles(Func<string, string, IReadOnlyDictionary<string, string>> render)
    {
        var name = Argument("name");
        if (name is null || !Regex.IsMatch(name, "^[A-Za-z_][A-Za-z0-9_]*$")) { Error("Use a simple C# class name."); return 1; }
        var root = ServiceScope.Current.GetRequiredService<IHostEnvironment>().ContentRootPath;
        try
        {
            var files = render(ApplicationFiles.RootNamespace(root), name);
            var destinations = files.Keys.ToDictionary(relative => relative, relative => ApplicationFiles.Destination(root, relative));
            if (destinations.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != destinations.Count) throw new InvalidOperationException("Duplicate generated destination.");
            foreach (var (relative, path) in destinations)
                if (File.Exists(path) && !Flag("force")) { Error($"{relative} already exists. Use --force to overwrite it."); return 1; }
            foreach (var (relative, content) in files)
            {
                var path = destinations[relative];
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    await File.WriteAllTextAsync(temporary, content.ReplaceLineEndings("\n"), new UTF8Encoding(false), Stopping);
                    File.Move(temporary, path, overwrite: Flag("force"));
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
                Info($"  Created: {relative}");
            }
            return 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.Xml.XmlException)
        {
            Error(e.Message); return 1;
        }
    }

    /// <summary>Generate one C# class in an application-relative folder; names may contain subfolders.</summary>
    protected async Task<int> Generate(string directory, string namespaceSuffix, Func<string, string, string> render)
    {
        var name = Argument("name");
        if (name is null || !Regex.IsMatch(name, @"^([A-Za-z_][A-Za-z0-9_]*[/\\])*[A-Za-z_][A-Za-z0-9_]*$"))
        {
            Error("Use a class name with letters, digits, and _ (subfolders with /).");
            return 1;
        }
        var root = ServiceScope.Current.GetRequiredService<IHostEnvironment>().ContentRootPath;
        try
        {
            var parts = name.Split('/', '\\');
            var relative = string.Join('/', new[] { directory, string.Join('/', parts) + ".cs" });
            var path = ApplicationFiles.Destination(root, relative);
            if (File.Exists(path) && !Flag("force")) { Error($"{relative} already exists. Use --force to overwrite it."); return 1; }
            var ns = ApplicationFiles.RootNamespace(root) + "." + namespaceSuffix + string.Concat(parts[..^1].Select(p => "." + p));
            var content = render(ns, parts[^1]).ReplaceLineEndings("\n");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllTextAsync(temporary, content, new UTF8Encoding(false), Stopping);
                File.Move(temporary, path, overwrite: Flag("force"));
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            Info($"  Created: {relative}");
            return 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.Xml.XmlException)
        {
            Error(e.Message);
            return 1;
        }
    }
}
