using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using DotBlaze.Infolists.Components;
using DotBlaze.Schemas.Components;
using Microsoft.AspNetCore.Html;

namespace DotBlaze.Panel;

/// <summary>Helpers for the views of layout components, prime components and infolist entries.</summary>
public static class SchemaViews
{
    /// <summary>The opening tag of a layout's grid: fixed columns (collapsing to one on phones) or responsive columns per breakpoint.</summary>
    public static IHtmlContent GridStart(GridColumns columns, string? classes = null, string tag = "div")
    {
        var builder = new HtmlContentBuilder().AppendHtml("<" + tag + " class=\"panel-grid fi-grid");
        if (columns.IsResponsive)
        {
            builder.AppendHtml(" fi-grid-responsive");
            foreach (var breakpoint in GridColumns.Breakpoints) if (columns.At(breakpoint) is not null) builder.AppendHtml(" fi-grid-" + breakpoint);
        }
        if (classes is not null) builder.AppendHtml(" ").Append(classes);
        builder.AppendHtml("\" style=\"--panel-columns:" + columns.Max + ";--cols-default:" + columns.Default);
        foreach (var breakpoint in GridColumns.Breakpoints) if (columns.At(breakpoint) is int n) builder.AppendHtml(";--cols-" + breakpoint + ":" + n);
        return builder.AppendHtml("\">");
    }

    /// <summary>What closures of prime components receive.</summary>
    public static Schemas.SchemaState State(ComponentView view) => new(view.Schema.Record, view.Schema.Values, view.Schema.Operation);

    /// <summary>The component's children rendered into a grid with the layout's columns.</summary>
    public static SchemaView Children(ComponentView view, IReadOnlyList<Schemas.Component> children, GridColumns columns) => view.Children(children, columns.Max);

    /// <summary>Whether any field inside the components has a validation error (tabs and wizard steps are marked).</summary>
    public static bool HasErrors(IEnumerable<Schemas.Component> components, IReadOnlyDictionary<string, string> errors) =>
        errors.Count > 0 && Schemas.Schema.Make().Components(components.ToArray()).Flatten().Any(c => c.Name.Length > 0 && errors.ContainsKey(c.Name));

    /// <summary>A URL that is safe in href/src: http(s), mailto, tel, relative or a fragment; otherwise null.</summary>
    public static string? SafeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var trimmed = url.Trim();
        var compact = string.Concat(trimmed.Where(c => !char.IsControl(c) && !char.IsWhiteSpace(c)));
        var colon = compact.IndexOf(':');
        if (colon < 0 || compact[..colon].IndexOfAny(['/', '?', '#']) >= 0) return trimmed;
        return compact[..colon].ToLowerInvariant() is "http" or "https" or "mailto" or "tel" ? trimmed : null;
    }

    /// <summary>An image URL: stored paths are resolved with the disk's URL; URLs are kept when safe.</summary>
    public static string? ImageUrl(string path, string? disk)
    {
        if (path.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)) return path.Contains("svg", StringComparison.OrdinalIgnoreCase) ? null : path;
        if (ImageEntry.IsUrl(path)) return SafeUrl(path);
        try { return SafeUrl(DotBlaze.Storage.Disk(disk).Url(path)); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>The CSS class of a color (fi-color-{name}) or nothing.</summary>
    public static string Color(string? color) => color is null ? "" : " fi-color fi-color-" + color;

    /// <summary>A copy-to-clipboard button for the value.</summary>
    public static IHtmlContent CopyButton(string value, string message, string label = "Copy")
    {
        return new HtmlContentBuilder().AppendHtml("<button type=\"button\" class=\"fi-copy-btn\" data-fi-copy=\"").Append(value)
            .AppendHtml("\" data-fi-copy-message=\"").Append(message).AppendHtml("\" aria-label=\"").Append(label).AppendHtml("\" title=\"").Append(label).AppendHtml("\">")
            .AppendHtml(PanelIcons.Svg("m-clipboard-document", "fi-icon-sm")).AppendHtml("</button>");
    }

    /// <summary>The opening markup of an entry: the dl wrapper, the label (with hint) and the opening dd.</summary>
    public static IHtmlContent EntryStart(ComponentView view, string? kind = null)
    {
        var entry = (Entry)view.Component;
        var builder = new HtmlContentBuilder().AppendHtml("<dl class=\"fi-in-entry");
        if (kind is not null) builder.AppendHtml(" fi-in-entry-" + kind);
        if (entry.IsInlineLabel) builder.AppendHtml(" fi-in-entry-has-inline-label");
        if (entry.AlignmentName is { } align) builder.AppendHtml(" fi-align-" + align);
        builder.AppendHtml("\">");
        var hint = entry.HintText is not null || entry.HintIconName is not null;
        if (!entry.IsLabelHidden || hint)
        {
            builder.AppendHtml("<div class=\"fi-in-entry-label-ctn\">");
            builder.AppendHtml(entry.IsLabelHidden ? "<dt class=\"fi-in-entry-label sr-only\">" : "<dt class=\"fi-in-entry-label\">").Append(entry.LabelText).AppendHtml("</dt>");
            if (hint)
            {
                builder.AppendHtml("<span class=\"fi-in-entry-hint" + Color(entry.HintColorName) + "\"");
                if (entry.HintTooltipText is not null) builder.AppendHtml(" title=\"").Append(entry.HintTooltipText).AppendHtml("\"");
                builder.AppendHtml(">");
                if (entry.HintText is not null) builder.AppendHtml("<span>").Append(entry.HintText).AppendHtml("</span>");
                if (entry.HintIconName is not null) builder.AppendHtml(PanelIcons.Svg(entry.HintIconName, "fi-icon-sm"));
                builder.AppendHtml("</span>");
            }
            builder.AppendHtml("</div>");
        }
        else builder.AppendHtml("<dt class=\"sr-only\">").Append(entry.LabelText).AppendHtml("</dt>");
        builder.AppendHtml("<dd class=\"fi-in-entry-content\"");
        if (entry.TooltipText is not null) builder.AppendHtml(" title=\"").Append(entry.TooltipText).AppendHtml("\"");
        return builder.AppendHtml(">");
    }

    /// <summary>The closing markup of an entry: the helper text and the closing tags.</summary>
    public static IHtmlContent EntryEnd(ComponentView view)
    {
        var entry = (Entry)view.Component;
        var builder = new HtmlContentBuilder();
        if (entry.HelperTextValue is not null) builder.AppendHtml("<p class=\"fi-in-entry-helper-text\">").Append(entry.HelperTextValue).AppendHtml("</p>");
        return builder.AppendHtml("</dd></dl>");
    }

    /// <summary>The placeholder of an empty entry (or nothing).</summary>
    public static IHtmlContent Placeholder(Entry entry) => entry.PlaceholderText is null ? HtmlString.Empty
        : new HtmlContentBuilder().AppendHtml("<span class=\"fi-in-placeholder\">").Append(entry.PlaceholderText).AppendHtml("</span>");

    /// <summary>The record's scalar properties as strings, so visibility conditions also work on view pages.</summary>
    public static IReadOnlyDictionary<string, string> RecordValues(object? record)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (record is null) return values;
        foreach (var property in record.GetType().GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0 || property.GetMethod?.IsPublic != true) continue;
            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (!(type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(DateOnly) || type == typeof(Guid))) continue;
            try { values[property.Name] = DotBlaze.Support.PropertyPath.Format(property.GetValue(record)); }
            catch (System.Reflection.TargetInvocationException) { }
        }
        return values;
    }

    static readonly HashSet<string> AllowedTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "abbr", "b", "blockquote", "br", "code", "dd", "del", "div", "dl", "dt", "em", "figcaption", "figure", "h1", "h2", "h3", "h4", "h5", "h6",
        "hr", "i", "img", "ins", "kbd", "li", "mark", "ol", "p", "pre", "q", "s", "small", "span", "strong", "sub", "sup", "table", "tbody", "td",
        "tfoot", "th", "thead", "tr", "u", "ul"
    };
    static readonly HashSet<string> DroppedTags = new(StringComparer.OrdinalIgnoreCase) { "script", "style", "iframe", "object", "embed", "template", "noscript", "textarea", "title", "svg", "math", "form", "input", "button", "select", "link", "meta", "base" };
    static readonly HashSet<string> AllowedAttributes = new(StringComparer.OrdinalIgnoreCase) { "href", "src", "alt", "title", "colspan", "rowspan", "class", "width", "height", "start", "cite", "datetime" };

    /// <summary>
    /// Sanitizes HTML for display: keeps a whitelist of formatting tags and attributes, drops scripts, styles, frames,
    /// forms, event handlers and URLs that are not http(s), mailto, tel or relative.
    /// </summary>
    public static string SanitizeHtml(string? html)
    {
        if (string.IsNullOrEmpty(html)) return "";
        var parser = new HtmlParser();
        var document = parser.ParseDocument("");
        var body = document.Body!;
        foreach (var node in parser.ParseFragment(html, body).ToArray()) body.AppendChild(node);
        Clean(body);
        return body.InnerHtml;
    }

    static void Clean(INode parent)
    {
        foreach (var node in parent.ChildNodes.ToArray())
        {
            if (node is IElement element)
            {
                if (DroppedTags.Contains(element.LocalName)) { parent.RemoveChild(node); continue; }
                Clean(element);
                if (!AllowedTags.Contains(element.LocalName))
                {
                    foreach (var child in element.ChildNodes.ToArray()) parent.InsertBefore(child, node);
                    parent.RemoveChild(node);
                    continue;
                }
                foreach (var attribute in element.Attributes.ToArray())
                {
                    var name = attribute.Name;
                    var keep = AllowedAttributes.Contains(name) && (name is not ("href" or "src" or "cite") || SafeUrl(attribute.Value) is not null);
                    if (name == "class") keep = System.Text.RegularExpressions.Regex.IsMatch(attribute.Value, "^[a-zA-Z0-9 _-]*$");
                    if (!keep) element.RemoveAttribute(name);
                }
                if (element.LocalName == "a" && element.HasAttribute("href")) element.SetAttribute("rel", "noopener noreferrer nofollow");
            }
            else if (node.NodeType is NodeType.Comment or NodeType.ProcessingInstruction) parent.RemoveChild(node);
        }
    }
}
