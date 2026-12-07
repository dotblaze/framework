using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Rx = System.Text.RegularExpressions.Regex;

namespace DotBlaze.Forms.Components;

/// <summary>A WYSIWYG editor (Quill). The state is HTML, sanitized to a safe subset whenever it is read or saved.</summary>
public sealed class RichEditor : Field<RichEditor>
{
    public static readonly string[] AllButtons = ["bold", "italic", "underline", "strike", "link", "h2", "h3", "blockquote", "codeBlock", "bulletList", "orderedList", "undo", "redo"];
    RichEditor(string name) : base(name) { InputType = "rich-editor"; }
    public static RichEditor Make(string name) => new(name);
    public IReadOnlyList<string> Buttons { get; private set; } = AllButtons;
    public RichEditor ToolbarButtons(params string[] buttons) { Buttons = Check(buttons); return this; }
    public RichEditor DisableToolbarButtons(params string[] buttons) { Buttons = Buttons.Except(buttons).ToArray(); return this; }
    public RichEditor DisableAllToolbarButtons() { Buttons = []; return this; }
    static string[] Check(string[] buttons) => buttons.All(AllButtons.Contains) ? buttons : throw new ArgumentException("Unknown toolbar button. Use: " + string.Join(", ", AllButtons));
    public override bool IsEmpty(string value) => base.IsEmpty(value) || string.IsNullOrWhiteSpace(WebUtility.HtmlDecode(Rx.Replace(value, "<[^>]*>", "")));
    public override string ReadValue(object? value) => HtmlSanitizer.Sanitize(base.ReadValue(value));
    public override object? ConvertValue(string value, Type type) => base.ConvertValue(IsEmpty(value) ? "" : HtmlSanitizer.Sanitize(value), type);
    protected override string? ValidateValue(string value, IReadOnlyDictionary<string, string> state)
    {
        if (MaximumLength is { } max && value.Length > max) return Message("max", $"{ValidationName} must be at most {max} characters.");
        return null;
    }
}

/// <summary>A Markdown textarea with a formatting toolbar and a preview tab. The state is the Markdown text.</summary>
public sealed class MarkdownEditor : Field<MarkdownEditor>
{
    public static readonly string[] AllButtons = ["bold", "italic", "strike", "link", "heading", "blockquote", "codeBlock", "bulletList", "orderedList", "table"];
    MarkdownEditor(string name) : base(name) { InputType = "markdown"; }
    public static MarkdownEditor Make(string name) => new(name);
    public IReadOnlyList<string> Buttons { get; private set; } = AllButtons;
    public MarkdownEditor ToolbarButtons(params string[] buttons) { Buttons = buttons.All(AllButtons.Contains) ? buttons : throw new ArgumentException("Unknown toolbar button."); return this; }
    public MarkdownEditor DisableToolbarButtons(params string[] buttons) { Buttons = Buttons.Except(buttons).ToArray(); return this; }
    public MarkdownEditor DisableAllToolbarButtons() { Buttons = []; return this; }
}

/// <summary>
/// Keeps only a safe subset of HTML: formatting tags, lists, headings, quotes, code and links with http(s), mailto or
/// relative URLs. Every other tag is dropped (script and style with their content), and every attribute except href
/// and Quill's ql-* classes is removed.
/// </summary>
public static partial class HtmlSanitizer
{
    static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    { "p", "br", "strong", "b", "em", "i", "u", "s", "strike", "del", "a", "ul", "ol", "li", "h1", "h2", "h3", "h4", "h5", "h6", "blockquote", "pre", "code", "span", "sub", "sup", "hr" };
    static readonly HashSet<string> Void = new(StringComparer.OrdinalIgnoreCase) { "br", "hr" };
    static readonly HashSet<string> Dropped = new(StringComparer.OrdinalIgnoreCase) { "script", "style", "iframe", "object", "embed", "template", "noscript", "textarea", "title", "svg", "math", "select" };

    [GeneratedRegex(@"\G<(/?)([a-zA-Z][a-zA-Z0-9]*)((?:\s+[^\s""'>/=]+(?:\s*=\s*(?:""[^""]*""|'[^']*'|[^\s""'>]+))?)*)\s*/?>", RegexOptions.CultureInvariant)]
    private static partial Regex TagPattern();
    [GeneratedRegex(@"([^\s""'>/=]+)(?:\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s""'>]+)))?", RegexOptions.CultureInvariant)]
    private static partial Regex AttributePattern();

    public static string Sanitize(string? html)
    {
        if (string.IsNullOrEmpty(html)) return "";
        if (html.Length > 1_000_000) throw new FormatException("The HTML is too long.");
        var output = new StringBuilder(html.Length);
        var open = new List<string>();
        string? skipping = null;
        var i = 0;
        while (i < html.Length)
        {
            var c = html[i];
            if (c == '<')
            {
                if (string.CompareOrdinal(html, i, "<!--", 0, 4) == 0)
                {
                    var end = html.IndexOf("-->", i + 4, StringComparison.Ordinal);
                    i = end < 0 ? html.Length : end + 3; continue;
                }
                var match = TagPattern().Match(html, i);
                if (!match.Success) { if (skipping is null) output.Append("&lt;"); i++; continue; }
                i += match.Length;
                var closing = match.Groups[1].Value == "/";
                var name = match.Groups[2].Value.ToLowerInvariant();
                if (skipping is not null) { if (closing && name == skipping) skipping = null; continue; }
                if (Dropped.Contains(name)) { if (!closing && !match.Value.EndsWith("/>", StringComparison.Ordinal)) skipping = name; continue; }
                if (!Allowed.Contains(name)) continue;
                if (closing)
                {
                    var index = open.LastIndexOf(name);
                    if (index < 0) continue;
                    for (var j = open.Count - 1; j >= index; j--) output.Append("</").Append(open[j]).Append('>');
                    open.RemoveRange(index, open.Count - index);
                    continue;
                }
                output.Append('<').Append(name);
                foreach (Match attribute in AttributePattern().Matches(match.Groups[3].Value))
                {
                    var attributeName = attribute.Groups[1].Value.ToLowerInvariant();
                    var raw = attribute.Groups[2].Success ? attribute.Groups[2].Value : attribute.Groups[3].Success ? attribute.Groups[3].Value : attribute.Groups[4].Value;
                    var value = WebUtility.HtmlDecode(raw);
                    if (attributeName == "href" && name == "a" && SafeUrl(value) is { } url)
                        output.Append(" href=\"").Append(WebUtility.HtmlEncode(url)).Append("\" rel=\"noopener noreferrer nofollow\"");
                    else if (attributeName == "class" && value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(k => Rx.IsMatch(k, "^ql-[a-z0-9-]{1,40}$")).ToArray() is { Length: > 0 } classes)
                        output.Append(" class=\"").Append(string.Join(' ', classes)).Append('"');
                }
                output.Append('>');
                if (!Void.Contains(name)) open.Add(name);
                continue;
            }
            if (skipping is not null) { i++; continue; }
            if (c == '>') output.Append("&gt;");
            else if (c == '&')
            {
                var entity = Rx.Match(html[i..Math.Min(html.Length, i + 12)], "^&(?:[a-zA-Z][a-zA-Z0-9]{1,8}|#[0-9]{1,7}|#x[0-9a-fA-F]{1,6});");
                output.Append(entity.Success ? entity.Value : "&amp;");
                i += entity.Success ? entity.Length : 1; continue;
            }
            else if (c == '"') output.Append("&quot;");
            else output.Append(c);
            i++;
        }
        for (var j = open.Count - 1; j >= 0; j--) output.Append("</").Append(open[j]).Append('>');
        return output.ToString();
    }

    static string? SafeUrl(string value)
    {
        var url = new string(value.Where(ch => !char.IsControl(ch) && !char.IsWhiteSpace(ch)).ToArray());
        if (url.Length == 0 || url.Length > 2048) return null;
        if (url.StartsWith('/') || url.StartsWith('#') || url.StartsWith('?')) return url.StartsWith("//", StringComparison.Ordinal) ? null : url;
        var colon = url.IndexOf(':');
        var slash = url.IndexOfAny(['/', '?', '#']);
        if (colon < 0 || (slash >= 0 && slash < colon)) return url;
        var scheme = url[..colon].ToLowerInvariant();
        return scheme is "http" or "https" or "mailto" or "tel" ? url : null;
    }
}
