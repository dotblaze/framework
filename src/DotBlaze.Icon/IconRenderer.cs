using System.Collections.Concurrent;
using System.Xml;
using System.Xml.Linq;
using Microsoft.AspNetCore.Html;

namespace DotBlaze.Icon;

/// <summary>Resolves bundled icon names to inline SVG, preserving the source geometry.</summary>
public sealed class IconRenderer : IComponentRenderer
{
    const string ResourcePrefix = "DotBlaze.Icon.";
    static readonly System.Reflection.Assembly Assembly = typeof(IconRenderer).Assembly;
    static readonly HashSet<string> Resources = new(Assembly.GetManifestResourceNames(), StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, Svg> cache = new(StringComparer.Ordinal);

    public IHtmlContent? Render(string name, ComponentAttributes attributes)
    {
        if (!name.StartsWith("heroicon-", StringComparison.Ordinal)
            && !name.StartsWith("lucide-", StringComparison.Ordinal)
            && !name.StartsWith("feather-", StringComparison.Ordinal)) return null;

        var resource = ResourcePrefix + name + ".svg";
        if (!Resources.Contains(resource))
            throw new InvalidOperationException($"Icon '{name}' was not found in DotBlaze.Icon. Check the pack prefix and SVG filename.");

        var svg = cache.GetOrAdd(resource, Load);
        var defaults = new Dictionary<string, object?>(svg.Attributes, StringComparer.OrdinalIgnoreCase);
        // Heroicons ships aria-hidden=true; labelled icons must not inherit that default.
        var labelled = !string.IsNullOrWhiteSpace(attributes.Get("aria-label"))
            || !string.IsNullOrWhiteSpace(attributes.Get("aria-labelledby"));
        if (labelled)
        {
            defaults.Remove("aria-hidden");
            defaults["role"] = "img";
        }
        else defaults["aria-hidden"] = "true";
        defaults["focusable"] = "false";

        return new HtmlContentBuilder().AppendHtml("<svg ")
            .AppendHtml(attributes.Merge(defaults))
            .AppendHtml(">").AppendHtml(svg.Content).AppendHtml("</svg>");
    }

    static Svg Load(string resource)
    {
        using var stream = Assembly.GetManifestResourceStream(resource)!;
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var root = XElement.Load(reader);
        if (root.Name != XName.Get("svg", "http://www.w3.org/2000/svg"))
            throw new InvalidOperationException($"Invalid bundled SVG: {resource}");
        return new Svg(root.Attributes().ToDictionary(a => a.Name.ToString(), a => (object?)a.Value),
            string.Concat(root.Nodes().Select(n => n.ToString(SaveOptions.DisableFormatting))));
    }

    sealed record Svg(Dictionary<string, object?> Attributes, string Content);
}
