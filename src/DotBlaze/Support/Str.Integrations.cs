using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using AnyAscii;
using Markdig;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Parsers;
using Markdig.Renderers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace DotBlaze.Support;

public static partial class Str
{
    static readonly TimeSpan IntegrationRegexTimeout = TimeSpan.FromSeconds(1);
    static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>ASCII transliteration using AnyAscii, with German umlaut spelling for de locales.</summary>
    public static string Ascii(string value, string language = "en")
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(language);
        // shortcut: other locales use AnyAscii's language-neutral mappings; add locale rules when parity requires them.
        if (language.Split('-', '_')[0].Equals("de", StringComparison.OrdinalIgnoreCase))
            value = value.Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue")
                .Replace("Ä", "AE").Replace("Ö", "OE").Replace("Ü", "UE");
        return AnyAscii.Transliteration.Transliterate(value);
    }

    /// <summary>Transliterate Unicode; strict first applies compatibility normalization (not PHP's optional ICU engine).</summary>
    public static string Transliterate(string value, string unknown = "?", bool strict = false)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(unknown);
        // shortcut: strict approximates PHP's optional ICU pathway with NFKC and AnyAscii; use ICU only if exact mappings become required.
        if (strict) value = string.Concat(value.Normalize(NormalizationForm.FormKC).EnumerateRunes()
            .Where(rune => Rune.GetUnicodeCategory(rune) != UnicodeCategory.NonSpacingMark)
            .Select(rune => rune.ToString())).Normalize(NormalizationForm.FormKC);
        var result = new StringBuilder(value.Length);
        foreach (var rune in value.EnumerateRunes())
        {
            if (rune.IsAscii) { result.Append((char)rune.Value); continue; }
            var replacement = rune.Transliterate();
            if (!replacement.IsEmpty) result.Append(Encoding.ASCII.GetString(replacement));
            else if (Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format))
                result.Append(unknown);
        }
        return result.ToString();
    }

    /// <summary>GitHub-style Markdown. HTML is stripped and unsafe links disabled by default. HTML allow is for trusted input only.</summary>
    public static string Markdown(string value, string htmlInput = "strip", bool allowUnsafeLinks = false) =>
        RenderMarkdown(value, htmlInput, allowUnsafeLinks, inline: false);

    /// <summary>Render inline Markdown without interpreting block syntax. HTML allow is for trusted input only.</summary>
    public static string InlineMarkdown(string value, string htmlInput = "strip", bool allowUnsafeLinks = false) =>
        RenderMarkdown(value, htmlInput, allowUnsafeLinks, inline: true);

    static string RenderMarkdown(string value, string htmlInput, bool allowUnsafeLinks, bool inline)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (htmlInput is not ("strip" or "escape" or "allow"))
            throw new ArgumentException("HTML input must be strip, escape, or allow.", nameof(htmlInput));
        var builder = new MarkdownPipelineBuilder().UseEmphasisExtras(EmphasisExtraOptions.Strikethrough).UseAutoLinks();
        if (inline)
        {
            builder.BlockParsers.Clear();
            builder.BlockParsers.Add(new ParagraphBlockParser());
        }
        else builder.UsePipeTables().UseTaskLists();
        if (htmlInput == "escape") builder.DisableHtml();
        var pipeline = builder.Build();
        var document = Markdig.Markdown.Parse(value, pipeline);
        if (htmlInput == "strip")
        {
            foreach (var html in document.Descendants<HtmlInline>().ToArray()) html.Remove();
            foreach (var html in document.Descendants<HtmlBlock>().ToArray()) html.Parent?.Remove(html);
        }
        if (!allowUnsafeLinks)
        {
            foreach (var link in document.Descendants<LinkInline>())
                if (UnsafeMarkdownUrl(link.Url)) link.Url = "";
            foreach (var link in document.Descendants<AutolinkInline>())
                if (UnsafeMarkdownUrl(link.Url)) link.Url = "";
        }
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        var renderer = new HtmlRenderer(writer) { ImplicitParagraph = inline };
        pipeline.Setup(renderer);
        renderer.Render(document);
        return writer.ToString();
    }

    static bool UnsafeMarkdownUrl(string? url)
    {
        if (url is null) return false;
        var normalized = string.Concat(url.Where(c => !char.IsControl(c) && !char.IsWhiteSpace(c)));
        var colon = normalized.IndexOf(':');
        if (colon < 0 || normalized[..colon].IndexOfAny(['/', '?', '#']) >= 0) return false;
        return normalized[..colon].ToLowerInvariant() is not ("http" or "https" or "mailto" or "ftp");
    }

    /// <summary>Remove HTML tags using an HTML parser. Allowed tags retain their attributes: this is not an HTML sanitizer.</summary>
    public static string StripTags(string value, string? allowedTags = null)
    {
        ArgumentNullException.ThrowIfNull(value);
        var parser = new HtmlParser();
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(allowedTags))
            foreach (Match match in Regex.Matches(allowedTags, @"<\s*([a-zA-Z][a-zA-Z0-9]*)\s*>", RegexOptions.CultureInvariant, IntegrationRegexTimeout))
                allowed.Add(match.Groups[1].Value);
        var document = parser.ParseDocument("");
        var body = document.Body!;
        foreach (var node in parser.ParseFragment(value, body).ToArray()) body.AppendChild(node);
        var pending = new Stack<INode>(body.ChildNodes);
        while (pending.TryPop(out var node))
        {
            foreach (var child in node.ChildNodes) pending.Push(child);
            var parent = node.Parent!;
            if (node is IElement element && !allowed.Contains(element.LocalName))
            {
                foreach (var child in element.ChildNodes.ToArray()) parent.InsertBefore(child, node);
                parent.RemoveChild(node);
            }
            else if (node.NodeType == NodeType.Comment) parent.RemoveChild(node);
        }
        return body.InnerHtml;
    }

    public static string ToBase64(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

    /// <summary>Decode valid base64 containing UTF-8; invalid base64 or UTF-8 throws.</summary>
    public static string FromBase64(string value) => StrictUtf8.GetString(Convert.FromBase64String(value));

    /// <summary>A lowercase hexadecimal digest, not a password hash.</summary>
    public static string Hash(string value, string algorithm = "sha256")
    {
        ArgumentNullException.ThrowIfNull(algorithm);
        var name = algorithm.Replace("-", "").ToUpperInvariant() switch
        {
            "MD5" => HashAlgorithmName.MD5,
            "SHA1" => HashAlgorithmName.SHA1,
            "SHA256" => HashAlgorithmName.SHA256,
            "SHA384" => HashAlgorithmName.SHA384,
            "SHA512" => HashAlgorithmName.SHA512,
            "SHA3256" => HashAlgorithmName.SHA3_256,
            "SHA3384" => HashAlgorithmName.SHA3_384,
            "SHA3512" => HashAlgorithmName.SHA3_512,
            _ => throw new ArgumentException("Unsupported digest algorithm.", nameof(algorithm)),
        };
        using var hash = IncrementalHash.CreateHash(name);
        hash.AppendData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    public static Collection<string> Explode(string value, string delimiter, int? limit = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(delimiter);
        if (limit is >= 0) return new(value.Split(delimiter, Math.Max(1, limit.Value), StringSplitOptions.None));
        var parts = value.Split(delimiter, StringSplitOptions.None);
        return new(limit is null ? parts : parts.Take((int)Math.Max(0L, (long)parts.Length + limit.Value)));
    }

    /// <summary>Split with .NET regex syntax, preserving empty entries but omitting captured delimiters; bounded to one second.</summary>
    public static Collection<string> Split(string value, string pattern, int limit = -1)
    {
        var regex = new Regex(pattern, RegexOptions.CultureInvariant, IntegrationRegexTimeout);
        var parts = new List<string>();
        var offset = 0;
        foreach (Match match in regex.Matches(value))
        {
            if (limit > 0 && parts.Count == limit - 1) break;
            parts.Add(value[offset..match.Index]);
            offset = match.Index + match.Length;
        }
        parts.Add(value[offset..]);
        return new(parts);
    }

    public static Collection<string> Ucsplit(string value) =>
        new(Regex.Split(value, @"(?=\p{Lu})", RegexOptions.CultureInvariant, IntegrationRegexTimeout).Where(part => part.Length != 0));

    /// <summary>Scan sscanf-style d/i/u/o/x, floating point, s/c, scansets, n, widths, positional fields, suppression and literal %. Unmatched fields are null.</summary>
    /// <remarks>Positional and sequential fields cannot be mixed; positions must be unique and contiguous. C length modifiers are rejected; numbers use invariant culture.</remarks>
    public static Collection<object?> Scan(string value, string format)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(format);
        var tokens = ParseScanFormat(format);
        var result = new object?[tokens.Count(token => token.Position is not null)];
        var offset = 0;
        foreach (var (pattern, type, width, position) in tokens)
        {
            if (type == 'n') { if (position is not null) result[position.Value] = offset; continue; }
            if (type is not ('\0' or ' ' or 'c' or '['))
                while (offset < value.Length && char.IsWhiteSpace(value[offset])) offset++;
            var input = value[offset..];
            if (width is not null && input.Length > width) input = input[..width.Value];
            var match = Regex.Match(input, "\\A(?:" + pattern + ")", RegexOptions.CultureInvariant | RegexOptions.Singleline, IntegrationRegexTimeout);
            if (!match.Success) break;
            offset += match.Length;
            if (position is null) continue;
            var text = match.Value;
            result[position.Value] = type switch
            {
                'd' => long.Parse(text, CultureInfo.InvariantCulture),
                'u' => ParseScanUnsigned(text),
                'o' => ParseScanRadix(text, 8),
                'x' or 'X' => ParseScanRadix(text, 16),
                'i' => ParseScanRadix(text, 0),
                'f' or 'F' or 'e' or 'E' or 'g' or 'G' => double.Parse(text, CultureInfo.InvariantCulture),
                _ => text,
            };
        }
        return new(result);
    }

    static ulong ParseScanUnsigned(string text) => text.StartsWith('-')
        ? unchecked(0UL - ulong.Parse(text[1..], CultureInfo.InvariantCulture))
        : ulong.Parse(text.TrimStart('+'), CultureInfo.InvariantCulture);

    static long ParseScanRadix(string text, int radix)
    {
        var negative = text.StartsWith('-');
        text = text.TrimStart('+', '-');
        if (radix == 0) radix = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? 16 : text.StartsWith('0') ? 8 : 10;
        if (radix == 16 && text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) text = text[2..];
        var magnitude = Convert.ToUInt64(text, radix);
        if (!negative) return checked((long)magnitude);
        return magnitude == 1UL << 63 ? long.MinValue : checked(-(long)magnitude);
    }

    static List<(string Pattern, char Type, int? Width, int? Position)> ParseScanFormat(string format)
    {
        var tokens = new List<(string Pattern, char Type, int? Width, int? Position)>();
        bool? positional = null;
        var assigned = 0;
        for (var i = 0; i < format.Length; i++)
        {
            var c = format[i];
            if (char.IsWhiteSpace(c)) { tokens.Add((@"\s*", ' ', null, null)); continue; }
            if (c != '%') { tokens.Add((Regex.Escape(c.ToString()), '\0', null, null)); continue; }
            if (++i == format.Length) throw new FormatException("Incomplete scan conversion.");
            if (format[i] == '%') { tokens.Add(("%", '\0', null, null)); continue; }
            var suppressed = format[i] == '*';
            if (suppressed && ++i == format.Length) throw new FormatException("Incomplete suppressed conversion.");
            var start = i;
            while (i < format.Length && char.IsAsciiDigit(format[i])) i++;
            int? number = i == start ? null : ParseScanSize(format[start..i]);
            var hasPosition = i < format.Length && format[i] == '$';
            int? position = null;
            if (hasPosition)
            {
                if (suppressed || number is null) throw new FormatException("Invalid scan position.");
                position = number - 1;
                start = ++i;
                while (i < format.Length && char.IsAsciiDigit(format[i])) i++;
                number = i == start ? null : ParseScanSize(format[start..i]);
            }
            if (!suppressed)
            {
                if (positional is not null && positional != hasPosition) throw new FormatException("Cannot mix positional and sequential scan fields.");
                positional = hasPosition;
                position ??= assigned;
                assigned++;
            }
            int? width = number;
            if (i == format.Length) throw new FormatException("Incomplete scan conversion.");
            c = format[i];
            string pattern;
            if (c == '[')
            {
                var set = new StringBuilder("[");
                if (++i == format.Length) throw new FormatException("Unclosed scan character set.");
                if (format[i] == '^') { set.Append('^'); i++; }
                if (i < format.Length && format[i] == ']') { set.Append(@"\]"); i++; }
                var count = 0;
                for (; i < format.Length && format[i] != ']'; i++, count++)
                {
                    var ch = format[i];
                    if (ch == '-' && count > 0 && i + 1 < format.Length && format[i + 1] != ']') set.Append('-');
                    else set.Append(Regex.Escape(ch.ToString()).Replace("-", @"\-"));
                }
                if (i == format.Length) throw new FormatException("Unclosed scan character set.");
                pattern = set.Append("]+").ToString();
            }
            else pattern = c switch
            {
                'd' or 'u' => @"[+-]?[0-9]+",
                'i' => @"[+-]?(?:0[xX][0-9a-fA-F]+|0[0-7]*|[1-9][0-9]*)",
                'o' => @"[+-]?[0-7]+",
                'x' or 'X' => @"[+-]?(?:0[xX])?[0-9a-fA-F]+",
                'f' or 'F' or 'e' or 'E' or 'g' or 'G' => @"[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?",
                's' => @"\S+",
                'c' => ".{1," + (width ?? 1).ToString(CultureInfo.InvariantCulture) + "}",
                'n' => "",
                _ => throw new FormatException($"Unsupported scan conversion %{c}."),
            };
            _ = new Regex(pattern, RegexOptions.CultureInvariant, IntegrationRegexTimeout);
            tokens.Add((pattern, c, width, position));
        }
        var positions = tokens.Where(token => token.Position is not null).Select(token => token.Position!.Value).ToArray();
        if (positions.Any(position => position >= assigned) || positions.Distinct().Count() != assigned)
            throw new FormatException("Scan positions must be unique and contiguous, starting at one.");
        return tokens;
    }

    static int ParseScanSize(string value) => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var size) && size > 0
        ? size : throw new FormatException("Scan widths and positions must be positive integers within Int32 range.");

    /// <summary>Portable lexical basename accepting slash and backslash separators.</summary>
    public static string Basename(string value, string suffix = "")
    {
        var path = value.Replace('\\', '/').TrimEnd('/');
        var name = path[(path.LastIndexOf('/') + 1)..];
        return suffix.Length != 0 && name.EndsWith(suffix, StringComparison.Ordinal) ? name[..^suffix.Length] : name;
    }

    /// <summary>Portable lexical parent path; does not resolve dot segments or access the filesystem.</summary>
    public static string Dirname(string value, int levels = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(levels, 1);
        var path = value.Replace('\\', '/');
        var root = path.StartsWith('/') ? "/" : path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1..3] == ":/" ? path[..3] : ".";
        for (var i = 0; i < levels; i++)
        {
            path = path.TrimEnd('/');
            var slash = path.LastIndexOf('/');
            path = slash < 0 ? root : path[..slash].TrimEnd('/');
            if (path.Length < root.Length || path == root.TrimEnd('/')) path = root;
            if (path == root) break;
        }
        return path;
    }

    public static string ClassBasename(string value) => value[(value.LastIndexOfAny(['\\', '/', '.', '+']) + 1)..];
}
