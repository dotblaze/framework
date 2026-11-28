using System.Text;
using System.Text.RegularExpressions;

namespace DotBlaze;

/// <summary>A package-owned generator discovered like any Command. Declare {name} and {--f|force} in Signature.</summary>
public abstract class GeneratorCommand : Command
{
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
