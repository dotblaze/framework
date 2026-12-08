using System.Runtime.CompilerServices;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Http;

namespace DotBlaze.Panel;

/// <summary>The table state a live component adds to search, sort, page and filters (page size, grouping, column searches).</summary>
public sealed record TableExtras(string PerPage = "", string Group = "", bool GroupDescending = false, IReadOnlyDictionary<string, string>? ColumnSearches = null);

/// <summary>One summary under a column: its label and formatted value.</summary>
public sealed record SummaryValue(string Label, string Value);

/// <summary>A group of rows on the current page.</summary>
public sealed record TableGroupRows(int Start, int Count, string Key, string Title, string? Description,
    IReadOnlyDictionary<string, IReadOnlyList<SummaryValue>> Summaries);

/// <summary>What a table list adds to the page of rows: the state used, page size, groups and summaries.</summary>
public sealed class TableDetails
{
    public required TableState State { get; init; }
    /// <summary>The page size, or 0 when all records are shown.</summary>
    public int PerPage { get; init; }
    public Tables.Grouping.Group? Group { get; init; }
    public IReadOnlyList<TableGroupRows> Groups { get; init; } = [];
    public IReadOnlyDictionary<string, IReadOnlyList<SummaryValue>> PageSummaries { get; init; } = new Dictionary<string, IReadOnlyList<SummaryValue>>();
    public IReadOnlyDictionary<string, IReadOnlyList<SummaryValue>> AllSummaries { get; init; } = new Dictionary<string, IReadOnlyList<SummaryValue>>();
    public bool HasSummaries => AllSummaries.Count > 0;

    static readonly ConditionalWeakTable<ResourcePage, TableDetails> Attached = new();
    internal static void Attach(ResourcePage page, TableDetails details) => Attached.AddOrUpdate(page, details);
    /// <summary>The details of a listed page (null for pages not listed by a resource table).</summary>
    public static TableDetails? For(ResourcePage page) => Attached.TryGetValue(page, out var details) ? details : null;
}

/// <summary>
/// Hands a live component's extra table state to Resource.List for the rest of the request (stored in HttpContext.Items).
/// Each table component registers itself when it boots, so the list rendered next reads its state.
/// </summary>
public static class TableRequest
{
    const string Key = "DotBlaze.Panel.TableExtras";
    public static void Use(Func<TableExtras> extras)
    {
        if (Facade.Resolve<IHttpContextAccessor>().HttpContext is { } context) context.Items[Key] = extras;
    }
    public static TableExtras Current()
    {
        var context = Facade.Resolve<IHttpContextAccessor>().HttpContext;
        if (context?.Items[Key] is Func<TableExtras> extras) return extras();
        if (context is null || !HttpMethods.IsGet(context.Request.Method)) return new();
        // Plain GET (no live component yet): the URL query.
        var query = context.Request.Query;
        return new(query["perPage"].ToString(), query["group"].ToString(), query["groupDirection"] == "desc",
            query.Where(q => q.Key.StartsWith("search.", StringComparison.Ordinal)).ToDictionary(q => q.Key[7..], q => q.Value.ToString()));
    }
}

/// <summary>Helpers for the table views.</summary>
public static class PanelTableViews
{
    static readonly System.Text.RegularExpressions.Regex ColorName = new("^[a-z][a-z0-9-]{0,30}$");
    /// <summary>The fi-color-* class for a color name, or "" for an invalid name.</summary>
    public static string ColorClass(string? color, string fallback = "") =>
        color is not null && ColorName.IsMatch(color) ? "fi-color-" + color : fallback.Length > 0 ? "fi-color-" + fallback : "";
    /// <summary>A CSS class name made safe (letters, digits, dashes, underscores and spaces).</summary>
    public static string SafeClasses(string? classes) =>
        classes is null ? "" : System.Text.RegularExpressions.Regex.Replace(classes, "[^A-Za-z0-9_ :-]", "");
    /// <summary>The visible leaf columns, after the column manager's choices.</summary>
    public static IReadOnlyList<Column> VisibleColumns(ITable table, IReadOnlyCollection<string>? toggled) =>
        table.ColumnDefinitions.Where(c => IsVisible(c, toggled)).ToArray();
    public static bool IsVisible(Column column, IReadOnlyCollection<string>? toggled) =>
        !column.IsHidden && (!column.IsToggleable || (toggled is null ? !column.IsToggledHiddenByDefault : toggled.Contains(column.Name)));
    public static string Html(TextColumn column, string text) =>
        column.IsMarkdown ? DotBlaze.Support.Str.Markdown(text) : Formatting.SanitizeHtml(text);

    /// <summary>The opening td of a cell with the column's alignment, width, extra classes and attributes.</summary>
    public static IHtmlContent CellStart(Column column, string tag = "td")
    {
        var builder = new HtmlContentBuilder().AppendHtml("<" + tag + " class=\"fi-ta-cell fi-align-").Append(column.Alignment);
        if (column.ExtraClasses is { } classes) builder.AppendHtml(" ").Append(classes);
        if (column.IsWrapped) builder.AppendHtml(" fi-wrapped");
        builder.AppendHtml("\" data-column=\"").Append(column.Name).AppendHtml("\"");
        if (column.WidthValue is { } width) builder.AppendHtml(" style=\"width:").Append(width).AppendHtml("\"");
        return builder.AppendHtml(PanelViews.Attributes(column.ExtraAttributeValues)).AppendHtml(">");
    }

    /// <summary>A hidden element that refreshes the live table at the interval (validated by Table.Poll).</summary>
    public static IHtmlContent Poll(string? interval) => interval is null ? HtmlString.Empty
        : new HtmlString("<span hidden live:poll." + System.Text.RegularExpressions.Regex.Replace(interval, "[^0-9a-z]", "") + "=\"$refresh\"></span>");
}

/// <summary>The model of a content layout (Split, Stack, Panel) in a record of a table with a content layout.</summary>
public sealed record LayoutView(Tables.Columns.Layout.LayoutComponent Layout, ResourceRow Row, PanelView? Page, IReadOnlyCollection<string>? Toggled)
{
    public bool StandaloneLive { get; init; }
    public string? IdPrefix { get; init; }
}
