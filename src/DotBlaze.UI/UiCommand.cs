using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;

namespace DotBlaze.UI;

/// <summary>Available only in applications referencing DotBlaze.UI.</summary>
public sealed class UiCommand(IHostEnvironment environment) : Command
{
    public override string Signature => "ui {group? : component} {action? : install, list, or add} {name? : Component name for add}";
    public override string Description => "Install UI assets and copy components from the DotBlaze.UI catalog";

    public override async Task<int> Handle()
    {
        var group = Argument("group");
        var action = Argument("action");
        var name = Argument("name");
        if (group is not null and not "component")
        {
            Error($"Unknown UI command group '{group}'. Use dotblaze ui component [install|list|add <name>].");
            return 1;
        }
        if (action is null && name is null)
        {
            Line("dotblaze ui component install       Set up shared CSS (safe to repeat)");
            Line("dotblaze ui component list          List available components");
            Line("dotblaze ui component add <name>    Copy an editable component into resources/views/components/ui");
            return 0;
        }
        if (action == "list" && name is null)
        {
            foreach (var component in UiProvider.Components) Line(component);
            return 0;
        }
        try
        {
            if (action == "install" && name is null)
            {
                var css = Destination("resources/css/app.css");
                Destination("resources/css/ui.css");
                var existing = File.Exists(css) ? await File.ReadAllTextAsync(css, Stopping) : "";
                var content = AddImport(existing);
                var result = await Call("vendor:publish --package=DotBlaze.UI --tag=ui-assets");
                if (result != 0) return result;
                if (content != existing) await Save(css, content);
                Info("UI CSS installed. Run npm run build with your existing CSS build setup.");
                Line("Views need @using DotBlaze and @addTagHelper *, DotBlaze. Interactive components use Live.Scripts() in your layout.");
                Line("No icon package is required. Interactive components publish their required script when added; native components need no JavaScript. Existing files and theme overrides are preserved.");
                return 0;
            }
            if (action == "add" && name is not null)
            {
                if (!UiProvider.Components.Contains(name, StringComparer.Ordinal))
                { Error($"Unknown UI component '{name}'. Run dotblaze ui component list."); return 1; }
                var css = Destination("resources/css/app.css");
                if (!File.Exists(Destination("resources/css/ui.css")) || !File.Exists(css) || !HasImport(await File.ReadAllTextAsync(css, Stopping)))
                { Error("Run dotblaze ui component install before adding components."); return 1; }
                var published = await Call($"vendor:publish --package=DotBlaze.UI --tag=ui-{name}");
                if (published == 0 && name == "combobox")
                    Line($"Load the combobox script in your layout after Live.Scripts(): <script defer src=\"~/{UiProvider.ComboboxScript["wwwroot/".Length..]}\" asp-append-version=\"true\"></script>");
                if (published == 0 && UiProvider.Interactive.Contains(name))
                    Line($"Load the UI script once after Live.Scripts(): <script defer src=\"~/{UiProvider.InteractiveScript["wwwroot/".Length..]}\" asp-append-version=\"true\"></script>");
                if (published == 0 && UiProvider.Widgets.TryGetValue(name, out var assets))
                {
                    Line("Load these local assets once in your layout, after Live.Scripts() and before ui-widgets.js:");
                    foreach (var asset in assets)
                        Line(asset.EndsWith(".css")
                            ? $"<link rel=\"stylesheet\" href=\"~/vendor/ui/{asset}\" asp-append-version=\"true\" />"
                            : $"<script defer src=\"~/vendor/ui/{asset}\" asp-append-version=\"true\"></script>");
                    Line("<script defer src=\"~/js/ui-widgets.js\" asp-append-version=\"true\"></script>");
                    Line("Keep vendor LICENSES.txt. When upgrading, merge published assets deliberately; existing files are preserved.");
                }
                return published;
            }
            Error("Usage: dotblaze ui component [install|list|add <name>]");
            return 1;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        { Error(e.Message); return 1; }
    }

    static readonly Regex Imports = new("@import\\s+(?:url\\(\\s*)?[\\\"'](?<path>[^\\\"']+)[\\\"'][^;]*;", RegexOptions.IgnoreCase);
    static string WithoutComments(string css) => Regex.Replace(css, @"/\*.*?\*/", m => new string(' ', m.Length), RegexOptions.Singleline);
    static bool HasImport(string css) => Imports.Matches(WithoutComments(css)).Any(m => m.Groups["path"].Value is "./ui.css" or "ui.css");
    static string AddImport(string css)
    {
        if (HasImport(css)) return css;
        var matches = Imports.Matches(WithoutComments(css));
        var at = matches.Count > 0 ? matches[^1].Index + matches[^1].Length : 0;
        if (at == 0 && Regex.Match(css, "^\\s*@charset\\s+[^;]+;", RegexOptions.IgnoreCase) is { Success: true } charset) at = charset.Length;
        var newline = css.Contains("\r\n") ? "\r\n" : "\n";
        return css.Insert(at, (at > 0 ? newline : "") + "@import \"./ui.css\";" + newline);
    }

    string Destination(string relative)
    {
        // Only fixed catalog destinations are accepted; reject junctions before reading or changing app CSS.
        var path = Path.GetFullPath(environment.ContentRootPath);
        foreach (var part in relative.Split('/'))
        {
            path = Path.Combine(path, part);
            if ((File.Exists(path) || Directory.Exists(path) || new FileInfo(path).LinkTarget is not null)
                && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("UI destination crosses a symbolic link or junction.");
        }
        if (Directory.Exists(path)) throw new InvalidOperationException("UI destination is a directory.");
        return path;
    }

    async Task Save(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, content, new UTF8Encoding(false), Stopping);
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
