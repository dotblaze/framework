namespace DotBlaze.Tables.Columns;

/// <summary>
/// Shows text: plain, as badges, with icons and descriptions, formatted as dates, money or numbers, limited, listed,
/// as sanitized HTML or Markdown, copyable or linked.
/// </summary>
public sealed class TextColumn : Column
{
    TextColumn(string name) : base(name) { }
    public static TextColumn Make(string name) => new(name);

    public bool IsBadge { get; private set; }
    public string? DateFormat { get; private set; }
    public bool IsSince { get; private set; }
    public string? MoneyCurrency { get; private set; }
    public int MoneyDivideBy { get; private set; }
    public bool IsNumeric { get; private set; }
    public int? NumericDecimals { get; private set; }
    public string? NumberLocale { get; private set; }
    public int CharacterLimit { get; private set; }
    public int WordLimit { get; private set; }
    public string LimitEnd { get; private set; } = "...";
    public int LineClampValue { get; private set; }
    public string? PrefixText { get; private set; }
    public string? SuffixText { get; private set; }
    public bool IsListWithLineBreaks { get; private set; }
    public bool IsBulleted { get; private set; }
    public string? SeparatorText { get; private set; }
    public int ListLimit { get; private set; }
    public bool IsHtml { get; private set; }
    public bool IsMarkdown { get; private set; }
    /// <summary>xs, sm (default), md or lg.</summary>
    public string SizeValue { get; private set; } = "sm";
    /// <summary>thin, light, normal, medium, semibold, bold, extrabold or black.</summary>
    public string? WeightValue { get; private set; }
    /// <summary>sans, serif or mono.</summary>
    public string? FontFamilyValue { get; private set; }
    public bool IsCopyable { get; private set; }
    public string CopyMessage { get; private set; } = "Copied!";
    public Func<object?, string?>? ColorResolver { get; private set; }
    public Func<object?, string?>? IconResolver { get; private set; }
    public Func<object?, string?>? IconColorResolver { get; private set; }
    /// <summary>before (default) or after.</summary>
    public string IconPositionValue { get; private set; } = "before";
    public Func<object, string?>? DescriptionResolver { get; private set; }
    /// <summary>above or below (default).</summary>
    public string DescriptionPosition { get; private set; } = "below";

    public TextColumn Badge(bool enabled = true) { IsBadge = enabled; return this; }
    public TextColumn DateTime(string format = "MMM d, yyyy HH:mm:ss") { DateFormat = format; return this; }
    public TextColumn Date(string format = "MMM d, yyyy") => DateTime(format);
    public TextColumn Time(string format = "HH:mm:ss") => DateTime(format);
    /// <summary>Relative time: "3 days ago".</summary>
    public TextColumn Since() { IsSince = true; return this; }
    public TextColumn Money(string currency = "USD", int divideBy = 0, string? locale = null) { MoneyCurrency = currency; MoneyDivideBy = divideBy; NumberLocale = locale; return this; }
    public TextColumn Numeric(int? decimalPlaces = null, string? locale = null) { IsNumeric = true; NumericDecimals = decimalPlaces; NumberLocale = locale; return this; }
    public TextColumn Limit(int length = 100, string end = "...") { CharacterLimit = length; LimitEnd = end; return this; }
    public TextColumn Words(int words = 100, string end = "...") { WordLimit = words; LimitEnd = end; return this; }
    public TextColumn LineClamp(int lines) { ArgumentOutOfRangeException.ThrowIfLessThan(lines, 1); LineClampValue = lines; IsWrapped = true; return this; }
    public TextColumn Prefix(string prefix) { PrefixText = prefix; return this; }
    public TextColumn Suffix(string suffix) { SuffixText = suffix; return this; }
    /// <summary>Shows each item of a list state on its own line.</summary>
    public TextColumn ListWithLineBreaks(bool enabled = true) { IsListWithLineBreaks = enabled; return this; }
    /// <summary>Shows each item of a list state as a bullet point.</summary>
    public TextColumn Bulleted(bool enabled = true) { IsBulleted = enabled; IsListWithLineBreaks |= enabled; return this; }
    /// <summary>Splits a string state into list items ("a, b, c").</summary>
    public TextColumn Separator(string separator = ",") { SeparatorText = separator; return this; }
    /// <summary>Shows at most this many list items, then "and N more".</summary>
    public TextColumn LimitList(int items) { ListLimit = items; return this; }
    /// <summary>Renders the state as HTML, keeping only basic formatting tags (no attributes, scripts or links).</summary>
    public TextColumn Html(bool enabled = true) { IsHtml = enabled; return this; }
    /// <summary>Renders the state as Markdown (raw HTML stripped, unsafe links disabled).</summary>
    public TextColumn Markdown(bool enabled = true) { IsMarkdown = enabled; return this; }
    public TextColumn Size(string size)
    {
        if (size is not ("xs" or "sm" or "md" or "base" or "lg")) throw new ArgumentException("Use xs, sm, md or lg.", nameof(size));
        SizeValue = size == "base" ? "md" : size; return this;
    }
    public TextColumn Weight(string weight)
    {
        if (weight is not ("thin" or "extralight" or "light" or "normal" or "medium" or "semibold" or "bold" or "extrabold" or "black")) throw new ArgumentException("Use a font weight such as medium or bold.", nameof(weight));
        WeightValue = weight; return this;
    }
    public TextColumn FontFamily(string family)
    {
        if (family is not ("sans" or "serif" or "mono")) throw new ArgumentException("Use sans, serif or mono.", nameof(family));
        FontFamilyValue = family; return this;
    }
    /// <summary>Adds a copy-to-clipboard button behaviour to the cell.</summary>
    public TextColumn Copyable(bool enabled = true, string message = "Copied!") { IsCopyable = enabled; CopyMessage = message; return this; }
    /// <summary>A panel color name (primary, success, danger, warning, info, gray or a registered color) for the text or badge.</summary>
    public TextColumn Color(string color) { ColorResolver = _ => color; return this; }
    /// <summary>The color computed from the state: <c>.Color(state =&gt; state is "published" ? "success" : "gray")</c>.</summary>
    public TextColumn Color(Func<object?, string?> color) { ColorResolver = color; return this; }
    public TextColumn Icon(string icon) { IconResolver = _ => icon; return this; }
    public TextColumn Icon(Func<object?, string?> icon) { IconResolver = icon; return this; }
    public TextColumn IconColor(string color) { IconColorResolver = _ => color; return this; }
    public TextColumn IconColor(Func<object?, string?> color) { IconColorResolver = color; return this; }
    public TextColumn IconPosition(string position)
    {
        if (position is not ("before" or "after")) throw new ArgumentException("Use before or after.", nameof(position));
        IconPositionValue = position; return this;
    }
    /// <summary>Secondary text under (or above) the value, computed from the record.</summary>
    public TextColumn Description(Func<object, string?> description, string position = "below")
    {
        if (position is not ("above" or "below")) throw new ArgumentException("Use above or below.", nameof(position));
        DescriptionResolver = description; DescriptionPosition = position; return this;
    }
    public TextColumn Description(string description, string position = "below") => Description(_ => description, position);

    /// <summary>The formatted items of the cell (one for a scalar state, several for a list state).</summary>
    public IReadOnlyList<(object? State, string Text)> Items(object record)
    {
        var items = Formatting.Items(State(record), SeparatorText);
        return items.Select(item => (item, Format(item))).Where(item => item.Item2.Length > 0).ToArray();
    }

    public override string Display(object record) => string.Join(", ", Items(record).Select(i => i.Text));

    public override string Format(object? value)
    {
        if (value is null) return "";
        string text;
        if (Formatter is not null) text = Formatter(value);
        else if (IsSince) text = Formatting.Since(value);
        else if (DateFormat is not null) text = Formatting.Date(value, DateFormat);
        else if (MoneyCurrency is not null) text = Formatting.Money(value, MoneyCurrency, MoneyDivideBy, NumberLocale);
        else if (IsNumeric) text = Formatting.Numeric(value, NumericDecimals, NumberLocale);
        else text = base.Format(value);
        if (WordLimit > 0) text = Formatting.Words(text, WordLimit, LimitEnd);
        if (CharacterLimit > 0 && !IsHtml && !IsMarkdown) text = Formatting.Limit(text, CharacterLimit, LimitEnd);
        return text.Length == 0 ? text : PrefixText + text + SuffixText;
    }

    /// <summary>The full (unlimited) text, used as the tooltip of a limited cell.</summary>
    public string? FullText(object record) => CharacterLimit > 0 || WordLimit > 0
        ? string.Join(", ", Formatting.Items(State(record), SeparatorText).Select(item => Support.PropertyPath.Format(item))) : null;
}
