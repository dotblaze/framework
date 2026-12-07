using System.Collections;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace DotBlaze.Tables.Columns;

/// <summary>Number, money, date and text formatting shared by columns and summarizers.</summary>
public static partial class Formatting
{
    static readonly Dictionary<string, string> CurrencySymbols = new(StringComparer.OrdinalIgnoreCase)
    {
        ["USD"] = "$", ["EUR"] = "€", ["GBP"] = "£", ["JPY"] = "¥", ["CNY"] = "¥", ["INR"] = "₹", ["IDR"] = "Rp", ["AUD"] = "A$",
        ["CAD"] = "CA$", ["CHF"] = "CHF ", ["KRW"] = "₩", ["BRL"] = "R$", ["MXN"] = "MX$", ["SGD"] = "S$", ["MYR"] = "RM"
    };

    public static bool TryNumber(object? value, out decimal number)
    {
        number = 0;
        switch (value)
        {
            case null or bool: return false;
            case string text: return decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out number);
            case double d when double.IsNaN(d) || double.IsInfinity(d): return false;
            case float f when float.IsNaN(f) || float.IsInfinity(f): return false;
            case IConvertible convertible:
                try { number = convertible.ToDecimal(CultureInfo.InvariantCulture); return true; }
                catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException) { return false; }
            default: return false;
        }
    }

    /// <summary>"1,234.50" with the given decimals (null keeps up to 2 when the number has a fraction).</summary>
    public static string Numeric(object? value, int? decimals = null, string? locale = null)
    {
        if (!TryNumber(value, out var number)) return value?.ToString() ?? "";
        var culture = locale is null ? CultureInfo.GetCultureInfo("en-US") : CultureInfo.GetCultureInfo(locale);
        return decimals is int places ? number.ToString("N" + places, culture) : number.ToString(number == decimal.Truncate(number) ? "N0" : "#,##0.##", culture);
    }

    /// <summary>"$1,234.50"; divideBy turns stored cents into units.</summary>
    public static string Money(object? value, string currency = "USD", int divideBy = 0, string? locale = null)
    {
        if (!TryNumber(value, out var number)) return value?.ToString() ?? "";
        if (divideBy > 0) number /= divideBy;
        var culture = locale is null ? CultureInfo.GetCultureInfo("en-US") : CultureInfo.GetCultureInfo(locale);
        var symbol = CurrencySymbols.GetValueOrDefault(currency, currency.ToUpperInvariant() + " ");
        var places = currency.ToUpperInvariant() is "JPY" or "KRW" or "IDR" ? 0 : 2;
        var formatted = Math.Abs(number).ToString("N" + places, culture);
        return (number < 0 ? "-" : "") + symbol + formatted;
    }

    /// <summary>"3 days ago", "in 2 hours".</summary>
    public static string Since(object? value, DateTime? now = null)
    {
        DateTime? moment = value switch
        {
            DateTime date => date.Kind == DateTimeKind.Local ? date.ToUniversalTime() : date,
            DateTimeOffset offset => offset.UtcDateTime,
            DateOnly date => date.ToDateTime(TimeOnly.MinValue),
            _ => null
        };
        if (moment is null) return value?.ToString() ?? "";
        var span = (now ?? DateTime.UtcNow) - moment.Value;
        var future = span < TimeSpan.Zero;
        span = span.Duration();
        static string Unit(double count, string unit) => $"{(int)count} {unit}{((int)count == 1 ? "" : "s")}";
        var text = span.TotalSeconds < 45 ? "a few seconds"
            : span.TotalMinutes < 60 ? Unit(Math.Max(1, Math.Round(span.TotalMinutes)), "minute")
            : span.TotalHours < 24 ? Unit(Math.Round(span.TotalHours), "hour")
            : span.TotalDays < 30 ? Unit(Math.Round(span.TotalDays), "day")
            : span.TotalDays < 365 ? Unit(Math.Round(span.TotalDays / 30), "month")
            : Unit(Math.Round(span.TotalDays / 365), "year");
        return future ? "in " + text : text + " ago";
    }

    public static string Date(object? value, string format) => value switch
    {
        DateTime date => date.ToString(format, CultureInfo.InvariantCulture),
        DateTimeOffset date => date.ToString(format, CultureInfo.InvariantCulture),
        DateOnly date => date.ToString(format, CultureInfo.InvariantCulture),
        string text when DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed) => parsed.ToString(format, CultureInfo.InvariantCulture),
        _ => Support.PropertyPath.Format(value)
    };

    public static string Limit(string text, int length, string end = "...") =>
        length > 0 && text.Length > length ? text[..length].TrimEnd() + end : text;

    public static string Words(string text, int words, string end = "...")
    {
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words > 0 && parts.Length > words ? string.Join(' ', parts.Take(words)) + end : text;
    }

    /// <summary>The items of a list state (arrays and collections, not strings).</summary>
    public static IReadOnlyList<object?> Items(object? state, string? separator = null)
    {
        if (state is null) return [];
        if (state is string text) return separator is null ? [text] : text.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (state is IEnumerable items && state is not IDictionary) return items.Cast<object?>().ToArray();
        return [state];
    }

    static readonly HashSet<string> AllowedTags = ["b", "strong", "i", "em", "u", "s", "br", "p", "span", "small", "code", "mark", "ul", "ol", "li", "sub", "sup", "del", "ins"];

    /// <summary>
    /// Keeps a small set of formatting tags (b, i, em, strong, code, p, br, lists…) without any attributes and encodes everything else,
    /// so html() columns can show formatted text without allowing scripts, links or styles.
    /// </summary>
    public static string SanitizeHtml(string html)
    {
        var output = new StringBuilder();
        var position = 0;
        foreach (Match tag in TagPattern().Matches(html))
        {
            output.Append(WebUtility.HtmlEncode(WebUtility.HtmlDecode(html[position..tag.Index])));
            var name = tag.Groups[2].Value.ToLowerInvariant();
            if (AllowedTags.Contains(name)) output.Append(tag.Groups[1].Value.Length > 0 ? $"</{name}>" : name == "br" ? "<br>" : $"<{name}>");
            position = tag.Index + tag.Length;
        }
        output.Append(WebUtility.HtmlEncode(WebUtility.HtmlDecode(html[position..])));
        return output.ToString();
    }

    [GeneratedRegex(@"<(/?)\s*([a-zA-Z][a-zA-Z0-9]*)\b[^>]*>")]
    private static partial Regex TagPattern();

    [GeneratedRegex(@"^(#[0-9a-fA-F]{3,8}|(rgb|rgba|hsl|hsla|oklch|oklab|lab|lch)\([0-9a-zA-Z.,%\s/+-]{1,80}\)|[a-zA-Z]{3,20})$")]
    private static partial Regex CssColorPattern();

    /// <summary>True for a CSS color that is safe to put in a style attribute (#hex, rgb(), hsl(), oklch() or a color keyword).</summary>
    public static bool IsCssColor(string? value) => value is not null && CssColorPattern().IsMatch(value.Trim());

    /// <summary>True for a URL that is safe to link or load: http(s), protocol-relative excluded, or a site-relative path.</summary>
    public static bool IsSafeUrl(string? url) => url is not null &&
        (url.StartsWith('/') && !url.StartsWith("//") || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase));
}
