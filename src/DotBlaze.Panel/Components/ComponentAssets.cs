using DotBlaze.Support.Colors;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;

namespace DotBlaze.Components;

/// <summary>Component assets independent of panel routes. Include Live.Scripts and UI.Scripts once in the layout.</summary>
public static class ComponentAssets
{
    public static IHtmlContent Styles()
    {
        var version = typeof(ComponentAssets).Assembly.ManifestModule.ModuleVersionId.ToString("N");
        var css = new System.Text.StringBuilder(".db-components{");
        foreach (var (name, palette) in new Dictionary<string, Palette> { ["primary"] = Color.Indigo, ["danger"] = Color.Red, ["gray"] = Color.Zinc, ["info"] = Color.Blue, ["success"] = Color.Green, ["warning"] = Color.Amber })
            foreach (var (shade, value) in palette.Values) css.Append("--").Append(name).Append('-').Append(shade).Append(':').Append(value).Append(';');
        foreach (var shade in Palette.Shades)
            css.Append("--fi-gray-").Append(shade).Append(":var(--gray-").Append(shade).Append(");");
        css.Append('}');
        foreach (var name in new[] { "primary", "danger", "gray", "info", "success", "warning" })
        {
            css.Append(".db-components .fi-color-").Append(name).Append('{');
            foreach (var shade in Palette.Shades) css.Append("--color-").Append(shade).Append(":var(--").Append(name).Append('-').Append(shade).Append(");");
            css.Append('}');
        }
        return new HtmlString($"<link rel=\"stylesheet\" href=\"/_components/components.css?v={version}\" /><style>{css}</style>");
    }
    public static IHtmlContent Scripts() => new HtmlString($"<script defer src=\"/_components/components.js?v={typeof(ComponentAssets).Assembly.ManifestModule.ModuleVersionId:N}\"></script>");
}

public sealed class ComponentAssetsController : Controller
{
    public IActionResult Show(string asset)
    {
        if (asset is not ("components.css" or "components.js" or "maps.css" or "maps.js" or "calendar.css" or "calendar.js")) return NotFound();
        var stream = typeof(ComponentAssets).Assembly.GetManifestResourceStream("DotBlaze.Panel.assets." + asset);
        return stream is null ? NotFound() : File(stream, asset.EndsWith(".css") ? "text/css; charset=utf-8" : "text/javascript; charset=utf-8");
    }
}
