using System.Globalization;
using DotBlaze.Support;

namespace DotBlaze.Infolists.Components;
using SchemaGuard = global::DotBlaze.Schemas.Components.SchemaGuard;

/// <summary>
/// Text: formatted (date, money, numeric, limit), styled (color, size, weight, badge, icon), lists, links, HTML or Markdown.
/// </summary>
public sealed class TextEntry : Entry<TextEntry>
{
    TextEntry(string name) : base(name) { }
    Func<object?, string?>? colorResolver, iconResolver;
    Func<object?, string>? itemFormatter;
    public bool IsBadge { get; private set; }
    public string? ColorName { get; private set; }
    public string? IconName { get; private set; }
    public string IconPositionName { get; private set; } = "before";
    public string? IconColorName { get; private set; }
    public bool IsCopyable { get; private set; }
    public string CopyMessageText { get; private set; } = "Copied!";
    public int? CharacterLimit { get; private set; }
    public int? WordLimit { get; private set; }
    public int? LineClampValue { get; private set; }
    public bool IsListWithLineBreaks { get; private set; }
    public bool IsBulleted { get; private set; }
    public int? ListLimit { get; private set; }
    public bool IsExpandableList { get; private set; }
    public string? SeparatorText { get; private set; }
    public string? PrefixText { get; private set; }
    public string? SuffixText { get; private set; }
    public string SizeName { get; private set; } = "sm";
    public string? WeightName { get; private set; }
    public string? FontFamilyName { get; private set; }
    public bool IsHtml { get; private set; }
    public bool IsMarkdown { get; private set; }
    public bool IsProse { get; private set; }
    public static TextEntry Make(string name) => new(name);

    public TextEntry Badge(bool badge = true) { IsBadge = badge; return this; }
    /// <summary>A palette name (primary, success, danger, warning, info, gray or a registered color).</summary>
    public TextEntry Color(string color) { ColorName = SchemaGuard.Color(color); return this; }
    /// <summary>The color computed from each value: <c>.Color(state =&gt; state is "published" ? "success" : "gray")</c>.</summary>
    public TextEntry Color(Func<object?, string?> color) { colorResolver = color; return this; }
    public TextEntry Icon(string icon) { IconName = icon; return this; }
    public TextEntry Icon(Func<object?, string?> icon) { iconResolver = icon; return this; }
    /// <summary>before (default) or after.</summary>
    public TextEntry IconPosition(string position) { IconPositionName = SchemaGuard.OneOf(position, nameof(position), "before", "after"); return this; }
    public TextEntry IconColor(string color) { IconColorName = SchemaGuard.Color(color); return this; }
    public TextEntry Copyable(bool copyable = true, string? message = null) { IsCopyable = copyable; if (message is not null) CopyMessageText = message; return this; }
    /// <summary>Cuts the text to this many characters and adds "...".</summary>
    public TextEntry Limit(int characters) { ArgumentOutOfRangeException.ThrowIfLessThan(characters, 1); CharacterLimit = characters; return this; }
    public TextEntry Words(int words) { ArgumentOutOfRangeException.ThrowIfLessThan(words, 1); WordLimit = words; return this; }
    public TextEntry LineClamp(int lines) { ArgumentOutOfRangeException.ThrowIfLessThan(lines, 1); LineClampValue = lines; return this; }
    /// <summary>Each item of a list on its own line.</summary>
    public TextEntry ListWithLineBreaks(bool lineBreaks = true) { IsListWithLineBreaks = lineBreaks; return this; }
    /// <summary>Each item of a list as a bullet point.</summary>
    public TextEntry Bulleted(bool bulleted = true) { IsBulleted = bulleted; if (bulleted) IsListWithLineBreaks = true; return this; }
    /// <summary>Shows only the first items and "and N more" (expandable on click when expandable is true).</summary>
    public TextEntry LimitList(int items, bool expandable = false) { ArgumentOutOfRangeException.ThrowIfLessThan(items, 1); ListLimit = items; IsExpandableList = expandable; return this; }
    public TextEntry ExpandableLimitedList(bool expandable = true) { IsExpandableList = expandable; return this; }
    /// <summary>Splits a text value into list items, e.g. Separator(",").</summary>
    public TextEntry Separator(string separator = ",") { SeparatorText = separator; return this; }
    public TextEntry Prefix(string prefix) { PrefixText = prefix; return this; }
    public TextEntry Suffix(string suffix) { SuffixText = suffix; return this; }
    /// <summary>xs, sm (default), md or lg.</summary>
    public TextEntry Size(string size) { SizeName = SchemaGuard.OneOf(size, nameof(size), SchemaGuard.Sizes); return this; }
    public TextEntry Weight(string weight) { WeightName = SchemaGuard.OneOf(weight, nameof(weight), SchemaGuard.Weights); return this; }
    public TextEntry FontFamily(string family) { FontFamilyName = SchemaGuard.OneOf(family, nameof(family), SchemaGuard.FontFamilies); return this; }
    /// <summary>Renders the value as HTML. It is sanitized: scripts, event handlers and unsafe URLs are removed.</summary>
    public TextEntry Html(bool html = true) { IsHtml = html; return this; }
    /// <summary>Renders the value as Markdown (raw HTML in it is stripped).</summary>
    public TextEntry Markdown(bool markdown = true) { IsMarkdown = markdown; return this; }
    public TextEntry Prose(bool prose = true) { IsProse = prose; return this; }

    /// <summary>Formats dates as <c>MMM d, yyyy</c> (or your format).</summary>
    public TextEntry Date(string format = "MMM d, yyyy") => UsingItemFormat(v => AsDate(v) is { } d ? d.ToString(format, CultureInfo.InvariantCulture) : PropertyPath.Format(v));
    public TextEntry DateTime(string format = "MMM d, yyyy HH:mm:ss") => Date(format);
    public TextEntry Time(string format = "HH:mm:ss") => Date(format);
    /// <summary>Relative time such as "3 days ago".</summary>
    public TextEntry Since() => UsingItemFormat(v => AsDate(v) is { } d ? Relative(d, System.DateTime.UtcNow) : PropertyPath.Format(v));
    /// <summary>A currency amount: <c>Money("usd")</c> gives $1,234.56. divideBy converts cents (100).</summary>
    public TextEntry Money(string currency = "usd", int divideBy = 0) => UsingItemFormat(v =>
    {
        if (AsDecimal(v) is not { } amount) return PropertyPath.Format(v);
        if (divideBy > 0) amount /= divideBy;
        var symbol = CurrencySymbol(currency);
        var text = Math.Abs(amount).ToString("N2", CultureInfo.InvariantCulture);
        return (amount < 0 ? "-" : "") + (symbol.Length == 1 || symbol.EndsWith('$') ? symbol + text : symbol + " " + text);
    });
    /// <summary>A number with thousands separators and the given decimal places (as stored when null).</summary>
    public TextEntry Numeric(int? decimalPlaces = null, string decimalSeparator = ".", string thousandsSeparator = ",") => UsingItemFormat(v =>
    {
        if (AsDecimal(v) is not { } number) return PropertyPath.Format(v);
        var format = new NumberFormatInfo { NumberDecimalSeparator = decimalSeparator, NumberGroupSeparator = thousandsSeparator };
        var places = decimalPlaces ?? Math.Max(0, (number.ToString(CultureInfo.InvariantCulture).Split('.') is { Length: 2 } parts ? parts[1].Length : 0));
        return number.ToString("N" + places, format);
    });
    TextEntry UsingItemFormat(Func<object?, string> format) { itemFormatter = format; return this; }

    /// <summary>The value's items as display text: list values, split strings or a single value; formatted, limited, prefixed.</summary>
    public IReadOnlyList<string> FormattedItems(object record) => FormatItems(State(record));
    public IReadOnlyList<string> FormatItems(object? state)
    {
        IEnumerable<object?> items = SeparatorText is not null && state is string text
            ? text.Split(SeparatorText, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : Items(state);
        return items.Select(FormatItem).Where(s => s.Length > 0).ToArray();
    }
    public string FormatItem(object? item)
    {
        var text = Formatter is not null ? Formatter(item) : itemFormatter is not null ? itemFormatter(item) : PropertyPath.Format(item);
        if (WordLimit is int words)
        {
            var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > words) text = string.Join(' ', parts.Take(words)) + "...";
        }
        if (CharacterLimit is int limit && text.Length > limit) text = text[..limit].TrimEnd() + "...";
        if (text.Length == 0) return text;
        return (PrefixText ?? "") + text + (SuffixText ?? "");
    }
    public override string Format(object? value) => string.Join(", ", FormatItems(value));
    public string? ResolveColor(object? item) => colorResolver?.Invoke(item) is { } c ? SchemaGuard.Color(c) : ColorName;
    public string? ResolveIcon(object? item) => iconResolver?.Invoke(item) ?? IconName;
    /// <summary>The raw item values matching <see cref="FormatItems"/> (for per-item colors and icons).</summary>
    public IReadOnlyList<object?> RawItems(object? state) => SeparatorText is not null && state is string text
        ? text.Split(SeparatorText, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        : Items(state);

    static System.DateTime? AsDate(object? value) => value switch
    {
        System.DateTime d => d,
        DateTimeOffset d => d.UtcDateTime,
        DateOnly d => d.ToDateTime(TimeOnly.MinValue),
        string s when System.DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) => d,
        _ => null
    };
    static decimal? AsDecimal(object? value) => value switch
    {
        null => null,
        string s => decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null,
        IConvertible c when value is not bool and not System.DateTime => Convert.ToDecimal(c, CultureInfo.InvariantCulture),
        _ => null
    };
    /// <summary>"just now", "5 minutes ago", "in 2 days".</summary>
    public static string Relative(System.DateTime value, System.DateTime now)
    {
        var utc = value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : value;
        var span = now - utc;
        var future = span < TimeSpan.Zero;
        span = span.Duration();
        string Unit(double n, string unit) { var count = (int)Math.Floor(n); var text = count + " " + unit + (count == 1 ? "" : "s"); return future ? "in " + text : text + " ago"; }
        if (span.TotalSeconds < 45) return future ? "in a few seconds" : "just now";
        if (span.TotalMinutes < 60) return Unit(Math.Max(1, span.TotalMinutes), "minute");
        if (span.TotalHours < 24) return Unit(span.TotalHours, "hour");
        if (span.TotalDays < 7) return Unit(span.TotalDays, "day");
        if (span.TotalDays < 30) return Unit(span.TotalDays / 7, "week");
        if (span.TotalDays < 365) return Unit(span.TotalDays / 30, "month");
        return Unit(span.TotalDays / 365, "year");
    }
    static string CurrencySymbol(string currency)
    {
        var code = currency.ToUpperInvariant();
        var known = code switch { "USD" => "$", "EUR" => "€", "GBP" => "£", "JPY" => "¥", "IDR" => "Rp", "INR" => "₹", "AUD" => "A$", "CAD" => "CA$", "CHF" => "CHF", "CNY" => "CN¥", _ => null };
        if (known is not null) return known;
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
        {
            try { var region = new RegionInfo(culture.Name); if (region.ISOCurrencySymbol == code) return region.CurrencySymbol; }
            catch (ArgumentException) { }
        }
        return code;
    }
}
