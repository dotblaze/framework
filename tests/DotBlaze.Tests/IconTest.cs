using System.Text.Encodings.Web;
using System.Xml;
using System.Xml.Linq;
using DotBlaze.Icon;
using Microsoft.AspNetCore.Html;

namespace DotBlaze.Tests;

public class IconTest
{
    readonly IconRenderer renderer = new();
    static ComponentAttributes Attributes(params (string Name, string? Value)[] values) =>
        new(values.Select(v => KeyValuePair.Create(v.Name, v.Value)));

    static string Html(IHtmlContent content)
    {
        using var writer = new StringWriter();
        content.WriteTo(writer, HtmlEncoder.Default);
        return writer.ToString();
    }

    [Theory]
    [InlineData("heroicon-s-heart", "currentColor")]
    [InlineData("heroicon-o-heart", "none")]
    [InlineData("heroicon-m-heart", "currentColor")]
    [InlineData("heroicon-c-heart", "currentColor")]
    [InlineData("lucide-heart", "none")]
    [InlineData("feather-heart", "none")]
    public void Renders_inline_svg_with_forwarded_attributes(string name, string fill)
    {
        var svg = XElement.Parse(Html(renderer.Render(name, Attributes(("class", "h-6 w-6 text-red-600"), ("data-test", "yes")))!));
        Assert.Equal("svg", svg.Name.LocalName);
        Assert.Equal(fill, svg.Attribute("fill")!.Value);
        Assert.Contains("h-6 w-6 text-red-600", svg.Attribute("class")!.Value);
        Assert.Equal("yes", svg.Attribute("data-test")!.Value);
        Assert.Equal("true", svg.Attribute("aria-hidden")!.Value);
        Assert.Equal("false", svg.Attribute("focusable")!.Value);
        Assert.NotEmpty(svg.Elements());
    }

    [Fact]
    public void Merges_source_classes_overrides_defaults_and_encodes_values()
    {
        const string label = "Love \"<script>&";
        var html = Html(renderer.Render("feather-heart", Attributes(("class", "custom"), ("stroke-width", "1"), ("aria-label", label)))!);
        var svg = XElement.Parse(html);
        Assert.Equal("feather feather-heart custom", svg.Attribute("class")!.Value);
        Assert.Equal("1", svg.Attribute("stroke-width")!.Value);
        Assert.Equal(label, svg.Attribute("aria-label")!.Value);
        Assert.DoesNotContain("<script>", html);
        Assert.Null(svg.Attribute("aria-hidden"));
        Assert.Equal("img", svg.Attribute("role")!.Value);
    }

    [Theory]
    [InlineData("aria-label", "Favourite")]
    [InlineData("aria-labelledby", "favourite-label")]
    public void Labelled_heroicons_are_not_hidden_and_cache_does_not_leak_attributes(string attribute, string value)
    {
        var labelled = XElement.Parse(Html(renderer.Render("heroicon-s-heart", Attributes((attribute, value)))!));
        Assert.Null(labelled.Attribute("aria-hidden"));
        Assert.Equal("img", labelled.Attribute("role")!.Value);
        var decorative = XElement.Parse(Html(renderer.Render("heroicon-s-heart", Attributes())!));
        Assert.Equal("true", decorative.Attribute("aria-hidden")!.Value);
        Assert.Null(decorative.Attribute(attribute));
        var explicitHidden = XElement.Parse(Html(renderer.Render("heroicon-s-heart", Attributes((attribute, value), ("aria-hidden", "true")))!));
        Assert.Equal("true", explicitHidden.Attribute("aria-hidden")!.Value);
    }

    [Theory]
    [InlineData("heroicon-missing")]
    [InlineData("lucide-../../heart")]
    [InlineData("feather-missing")]
    public void Unknown_icons_fail_clearly(string name) =>
        Assert.Contains(name, Assert.Throws<InvalidOperationException>(() => renderer.Render(name, Attributes())).Message);

    [Theory]
    [InlineData("alert")]
    [InlineData("ui.icon")]
    [InlineData("courier::alert")]
    public void Leaves_other_components_to_views(string name) => Assert.Null(renderer.Render(name, Attributes()));

    [Theory]
    [InlineData("heroicon", 1288)]
    [InlineData("lucide", 2449)]
    [InlineData("feather", 286)]
    public void Entire_embedded_catalog_is_safe_and_preserves_geometry(string pack, int count)
    {
        var assembly = typeof(IconRenderer).Assembly;
        const string prefix = "DotBlaze.Icon.";
        var resources = assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix + pack + "-", StringComparison.Ordinal)).ToArray();
        Assert.Equal(count, resources.Length);
        string[] elements = ["svg", "path", "circle", "ellipse", "line", "polyline", "polygon", "rect"];
        string[] attributes = ["xmlns", "viewBox", "fill", "stroke", "stroke-width", "stroke-linecap", "stroke-linejoin", "class", "aria-hidden", "data-slot", "d", "fill-rule", "clip-rule", "width", "height", "x", "y", "rx", "ry", "r", "cx", "cy", "x1", "x2", "y1", "y2", "points"];
        foreach (var resource in resources)
        {
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var source = XElement.Load(reader);
            foreach (var element in source.DescendantsAndSelf())
            {
                Assert.Equal("http://www.w3.org/2000/svg", element.Name.NamespaceName);
                Assert.Contains(element.Name.LocalName, elements);
                foreach (var attr in element.Attributes())
                {
                    Assert.Contains(attr.Name.ToString(), attributes);
                    Assert.DoesNotContain("url(", attr.Value.ToLowerInvariant());
                }
            }
            var name = resource[prefix.Length..^4];
            var rendered = XElement.Parse(Html(renderer.Render(name, Attributes())!));
            Assert.Equal(source.Attribute("viewBox")!.Value, rendered.Attribute("viewBox")!.Value);
            var originalGeometry = source.Descendants().Select(e => (e.Name, string.Join(";", e.Attributes())));
            var renderedGeometry = rendered.Descendants().Select(e => (e.Name, string.Join(";", e.Attributes().Where(a => !a.IsNamespaceDeclaration))));
            Assert.Equal(originalGeometry, renderedGeometry);
        }
    }
}
