namespace DotBlaze.Tables.Grouping;

/// <summary>
/// Groups table rows by a model property: rows are ordered by the property and each group gets a header row
/// (and summary rows when columns have summarizers). Users pick the grouping from the table's group dropdown.
/// </summary>
public sealed class Group
{
    Group(string attribute)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(attribute, "^[A-Za-z_][A-Za-z0-9_.]*$")) throw new ArgumentException("Use a property path.", nameof(attribute));
        Attribute = attribute;
        LabelText = System.Text.RegularExpressions.Regex.Replace(attribute.Split('.')[^1], "(?<=[a-z])([A-Z])", " $1");
    }
    public static Group Make(string attribute) => new(attribute);
    public string Attribute { get; }
    public string LabelText { get; private set; }
    public bool IsCollapsible { get; private set; }
    public bool IsTitlePrefixedWithLabel { get; private set; } = true;
    public bool IsDate { get; private set; }
    public Func<object, string?>? TitleResolver { get; private set; }
    public Func<object, string?>? DescriptionResolver { get; private set; }
    public Func<object, object?>? KeyResolver { get; private set; }

    public Group Label(string label) { LabelText = label; return this; }
    /// <summary>Lets users collapse the group's rows by clicking its header.</summary>
    public Group Collapsible(bool collapsible = true) { IsCollapsible = collapsible; return this; }
    /// <summary>Shows "Published" instead of "Status: Published" in group headers.</summary>
    public Group TitlePrefixedWithLabel(bool prefixed = true) { IsTitlePrefixedWithLabel = prefixed; return this; }
    /// <summary>Groups a date-time property by its date.</summary>
    public Group Date(bool enabled = true) { IsDate = enabled; return this; }
    public Group GetTitleFromRecordUsing(Func<object, string?> title) { TitleResolver = title; return this; }
    public Group GetDescriptionFromRecordUsing(Func<object, string?> description) { DescriptionResolver = description; return this; }
    /// <summary>The value rows are grouped by (defaults to the property, or its date for Date()).</summary>
    public Group GetKeyFromRecordUsing(Func<object, object?> key) { KeyResolver = key; return this; }

    public object? Key(object record)
    {
        if (KeyResolver is not null) return KeyResolver(record);
        var value = Support.PropertyPath.Read(record, Attribute);
        return IsDate ? value switch { DateTime d => DateOnly.FromDateTime(d), DateTimeOffset d => DateOnly.FromDateTime(d.DateTime), _ => value } : value;
    }
    public string KeyText(object record) => Support.PropertyPath.Format(Key(record));
    public string Title(object record)
    {
        var title = TitleResolver?.Invoke(record) ?? (Key(record) switch
        {
            null => "",
            DateOnly date => date.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture),
            bool b => b ? "Yes" : "No",
            var value => Support.PropertyPath.Format(value)
        });
        if (title.Length == 0) title = "–";
        return IsTitlePrefixedWithLabel ? LabelText + ": " + title : title;
    }
    public string? Description(object record) => DescriptionResolver?.Invoke(record);
}
