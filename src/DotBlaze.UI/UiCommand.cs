using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;

namespace DotBlaze.UI;

/// <summary>Available only in applications referencing DotBlaze.UI.</summary>
public sealed class UiCommand(IHostEnvironment environment) : Command
{
    public override string Signature => "ui {group? : component, layout or theme} {action? : install, list, or add} {name? : Catalog entry} {--force} {--dry-run}";
    public override string Description => "Install UI assets and add components, layouts or themes";

    public override async Task<int> Handle()
    {
        var group = Argument("group");
        var action = Argument("action");
        var name = Argument("name");
        if (group is "layout" or "theme")
        {
            try { return await Catalog(group, action, name); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
            { Error(e.Message); return 1; }
        }
        if (group is not null and not "component")
        {
            Error($"Unknown UI command group '{group}'. Use dotblaze ui component, dotblaze ui layout or dotblaze ui theme.");
            return 1;
        }
        if (action is null && name is null)
        {
            Line("dotblaze ui layout list | add <shell|sidebar|centered> [--dry-run] [--force]");
            Line("dotblaze ui theme list | add <teal|indigo|slate> [--dry-run] [--force]");
            Line("dotblaze ui component install       Set up shared CSS and scripts (safe to repeat)");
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
                Line("Views need @using DotBlaze and @addTagHelper *, DotBlaze. Add @using DotBlaze.UI to _ViewImports.blade.html and {{ UI.Scripts() }} once in your Blade layout to load installed UI assets automatically.");
                Line("All components are ready to use without component add. Use component add only to customize a local Blade override. Existing files and theme overrides are preserved.");
                return 0;
            }
            if (action == "add" && name is not null)
            {
                if (!UiProvider.Components.Contains(name, StringComparer.Ordinal))
                { Error($"Unknown UI component '{name}'. Run dotblaze ui component list."); return 1; }
                return await Call($"vendor:publish --package=DotBlaze.UI --tag=ui-{name}");
            }
            Error("Usage: dotblaze ui component [install|list|add <name>]");
            return 1;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        { Error(e.Message); return 1; }
    }

    async Task<int> Catalog(string group, string? action, string? name)
    {
        var layout = group == "layout";
        string[] entries = layout ? ["shell", "sidebar", "centered"] : ["teal", "indigo", "slate"];
        if (action == "list" && name == null) { foreach (var option in entries) Line(option); return 0; }
        if (action != "add" || name == null || !entries.Contains(name))
        { Error($"Use dotblaze ui {group} list, dotblaze ui {group} add <name> [--dry-run] [--force] or dotblaze ui component list."); return 1; }
        var relative = layout ? $"resources/views/layouts/{name}.blade.html" : $"resources/css/{name}.css";
        var content = layout
            ? "<!doctype html><html><head><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\" /><link rel=\"stylesheet\" href=\"/build/app.css\" /></head><body><main>@yield('content')</main></body></html>\n"
            : ":root { --ui-accent: #0f766e; --ui-checked: var(--ui-accent); --ui-accent-foreground: white; --ui-ring: var(--ui-accent); }\n";
        content = name switch
        {
            "sidebar" => content.Replace("<main>", "<div class=\"md:grid md:grid-cols-[16rem_1fr]\"><aside>@yield('navigation')</aside><main>").Replace("</main>", "</main></div>"),
            "centered" => content.Replace("<main>", "<main class=\"mx-auto max-w-lg px-4 py-12\">"),
            "indigo" => content.Replace("#0f766e", "#4338ca"),
            "slate" => content.Replace("#0f766e", "#334155"),
            _ => content
        };
        var path = Destination(relative);
        var manifest = Destination($"resources/ui-{group}.json");
        var json = System.Text.Json.JsonSerializer.Serialize(new { name, relative, version = 1 });
        var css = Destination("resources/css/app.css");
        var before = File.Exists(css) ? await File.ReadAllTextAsync(css, Stopping) : "";
        var after = layout ? before : AddImport(before, name + ".css");
        var files = new List<(string Path, string Content)> { (path, content), (manifest, json) };
        if (after != before) files.Add((css, after));
        foreach (var file in files)
        {
            Line(file.Path);
            if (file.Path != css && File.Exists(file.Path) && await File.ReadAllTextAsync(file.Path, Stopping) != file.Content && !Flag("force"))
            { Error("Existing file differs. Use --force to replace it."); return 1; }
        }
        if (!Flag("dry-run")) foreach (var file in files) await Save(file.Path, file.Content);
        return 0;
    }

    static readonly Regex Imports = new("@import\\s+(?:url\\(\\s*)?[\\\"'](?<path>[^\\\"']+)[\\\"'][^;]*;", RegexOptions.IgnoreCase);
    static string WithoutComments(string css) => Regex.Replace(css, @"/\*.*?\*/", m => new string(' ', m.Length), RegexOptions.Singleline);
    static string AddImport(string css, string file = "ui.css")
    {
        var matches = Imports.Matches(WithoutComments(css));
        if (matches.Any(m => m.Groups["path"].Value == file || m.Groups["path"].Value == "./" + file)) return css;
        var at = matches.Count > 0 ? matches[^1].Index + matches[^1].Length : 0;
        if (at == 0 && Regex.Match(css, "^\\s*@charset\\s+[^;]+;", RegexOptions.IgnoreCase) is { Success: true } charset) at = charset.Length;
        var newline = css.Contains("\r\n") ? "\r\n" : "\n";
        return css.Insert(at, (at > 0 ? newline : "") + $"@import \"./{file}\";" + newline);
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
