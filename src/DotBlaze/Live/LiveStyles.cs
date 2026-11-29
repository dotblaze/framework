namespace DotBlaze;

internal static class LiveStyles
{
    /// <summary>Wrap developer-authored CSS in a scope for one component; use :scope to style its root.</summary>
    public static string Render(string id, string? css)
    {
        if (string.IsNullOrWhiteSpace(css)) return "";
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (css.Contains("</style", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Component CSS must not contain a closing style tag.", nameof(css));

        var selectorId = string.Concat(id.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'
            ? c.ToString() : $"\\{(int)c:x} "));
        // shortcut: native @scope needs modern browsers; add a CSS parser only if older browsers must be supported.
        return $"<style>@scope ([live\\:id=\"{selectorId}\"]) to ([live\\:id]) {{\n{css}\n}}</style>";
    }
}
