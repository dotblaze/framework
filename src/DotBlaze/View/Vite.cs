using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Html;

namespace DotBlaze;

/// <summary>Vite development scripts and production manifest assets.</summary>
public static class Vite
{
    public static IHtmlContent Assets(params string[] entries) => Facade.Resolve<ViteAssets>().Render(entries);
    public static string Asset(string entry) => Facade.Resolve<ViteAssets>().Asset(entry);
}

internal sealed class ViteAssets(IWebHostEnvironment environment, IConfiguration config, IHttpContextAccessor accessor)
{
    string Root => environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot");
    string DirectoryName => SafePath(config["vite:build_directory"] ?? "build");
    string Base => accessor.HttpContext?.Request.PathBase.Value?.TrimEnd('/') ?? "";

    string? Hot()
    {
        if (!environment.IsDevelopment()) return null;
        var path = config["vite:hot_file"] ?? Path.Combine(Root, "hot");
        if (!Path.IsPathRooted(path)) path = Path.Combine(environment.ContentRootPath, path);
        if (!File.Exists(path)) return null;
        var url = File.ReadAllText(path).Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
            || uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            throw new InvalidOperationException("The Vite hot file must contain an HTTP(S) development server URL.");
        return url.TrimEnd('/');
    }

    Dictionary<string, Entry> Manifest()
    {
        var file = Path.Combine(Root, DirectoryName, ".vite", "manifest.json");
        if (!File.Exists(file)) throw new InvalidOperationException($"Vite manifest not found at '{file}'. Run the Vite production build.");
        return JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(file), JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("The Vite manifest is empty.");
    }

    string Url(string file) => $"{Base}/{DirectoryName}/{SafePath(file)}";
    static Entry Find(Dictionary<string, Entry> manifest, string key) => manifest.TryGetValue(key, out var entry)
        ? entry : throw new InvalidOperationException($"Vite manifest entry '{key}' was not found.");

    public string Asset(string entry)
    {
        SafePath(entry);
        return Hot() is { } hot ? $"{hot}/{entry}" : Url(Find(Manifest(), entry).File);
    }

    public IHtmlContent Render(string[] entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Length == 0) return HtmlString.Empty;
        foreach (var entry in entries) SafePath(entry);
        var tags = new List<string>();
        var emitted = new HashSet<string>(StringComparer.Ordinal);
        void Add(string tag) { if (emitted.Add(tag)) tags.Add(tag); }
        static string Encode(string value) => HtmlEncoder.Default.Encode(value);
        void Script(string url) => Add($"<script type=\"module\" src=\"{Encode(url)}\"></script>");
        void Style(string url) => Add($"<link rel=\"stylesheet\" href=\"{Encode(url)}\" />");
        if (Hot() is { } hot)
        {
            Script(hot + "/@vite/client");
            foreach (var entry in entries.Distinct(StringComparer.Ordinal))
            {
                if (entry.EndsWith(".css", StringComparison.OrdinalIgnoreCase)) Style($"{hot}/{entry}");
                else Script($"{hot}/{entry}");
            }
        }
        else
        {
            var manifest = Manifest();
            var visited = new HashSet<string>(StringComparer.Ordinal);
            void Dependencies(string key)
            {
                if (!visited.Add(key)) return;
                var entry = Find(manifest, key);
                foreach (var import in entry.Imports)
                {
                    Dependencies(import);
                    var file = Find(manifest, import).File;
                    if (file.EndsWith(".css", StringComparison.OrdinalIgnoreCase)) Style(Url(file));
                    else Add($"<link rel=\"modulepreload\" href=\"{Encode(Url(file))}\" crossorigin />");
                }
                foreach (var css in entry.Css) Style(Url(css));
            }
            foreach (var key in entries)
            {
                Dependencies(key);
                var entry = Find(manifest, key);
                if (entry.File.EndsWith(".css", StringComparison.OrdinalIgnoreCase)) Style(Url(entry.File));
                else Script(Url(entry.File));
            }
        }
        return new HtmlString(string.Join("\n", tags));
    }

    static string SafePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (path.IndexOfAny(['\\', ':', '?', '#', '\0']) >= 0 || path.Split('/').Any(p => p is "" or "." or ".."))
            throw new ArgumentException("Vite asset paths must be relative paths without traversal.", nameof(path));
        return path;
    }

    sealed class Entry
    {
        public string File { get; set; } = "";
        public string[] Css { get; set; } = [];
        public string[] Imports { get; set; } = [];
    }
}
