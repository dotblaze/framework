using System.Globalization;
using System.Net;
using System.Text;
using DotBlaze.Excel;
using DotBlaze.Pdf;

namespace DotBlaze.Report;

public sealed record Definition(string Group, string? Filter = null, string Measure = "sum", int Version = 1);
public sealed record Cell(string Row, string Column, decimal Value);

public sealed class Dataset<T>(IAsyncEnumerable<IEnumerable<T>> authorizedPages, Dictionary<string, Func<T, string?>> dimensions,
    Func<T, decimal> amount, int limit = 10000)
{
    public Dataset(Func<Task<IEnumerable<T>>> authorizedRows, Dictionary<string, Func<T, string?>> dimensions,
        Func<T, decimal> amount, int limit = 10000) : this(SinglePage(authorizedRows), dimensions, amount, limit) { }

    static async IAsyncEnumerable<IEnumerable<T>> SinglePage(Func<Task<IEnumerable<T>>> load) { yield return await load(); }

    public async Task<Cell[]> Pivot(Definition definition,
        string? column = null, int maxCells = 1000, CancellationToken token = default)
    {
        if (definition.Version != 1 || definition.Measure is not ("sum" or "count") ||
            !dimensions.TryGetValue(definition.Group, out var group) || column != null && !dimensions.ContainsKey(column))
            throw new ArgumentException("Unsupported report definition.");
        Dictionary<(string Row, string Column), decimal> cells = [];
        HashSet<string> rows = [], columns = [];
        var count = 0;
        token.ThrowIfCancellationRequested();
        await foreach (var page in authorizedPages.WithCancellation(token))
        foreach (var item in page)
        {
            token.ThrowIfCancellationRequested();
            var key = group(item) ?? "";
            if (!string.IsNullOrEmpty(definition.Filter) && key != definition.Filter) continue;
            if (++count > limit) throw new InvalidOperationException("Narrow the report.");
            var col = column == null ? "" : dimensions[column](item) ?? "";
            rows.Add(key); columns.Add(col);
            if ((long)rows.Count * columns.Count > maxCells) throw new InvalidOperationException("Narrow the pivot.");
            cells[(key, col)] = cells.GetValueOrDefault((key, col)) +
                (definition.Measure == "count" ? 1 : decimal.Round(amount(item), 2, MidpointRounding.AwayFromZero));
        }
        return cells.OrderBy(x => x.Key.Row, StringComparer.Ordinal).ThenBy(x => x.Key.Column, StringComparer.Ordinal)
            .Select(x => new Cell(x.Key.Row, x.Key.Column, x.Value)).ToArray();
    }
}

public sealed record PivotRow(string Label, IReadOnlyDictionary<string, decimal> Values, decimal Total);

public sealed class PivotSummary
{
    public IReadOnlyList<PivotRow> Rows { get; }
    public IReadOnlyDictionary<string, decimal> ColumnTotals { get; }
    public decimal GrandTotal { get; }

    public PivotSummary(IEnumerable<Cell> cells, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var columns = new SortedDictionary<string, decimal>(StringComparer.Ordinal);
        var rows = new List<PivotRow>();
        foreach (var group in cells.GroupBy(c => c.Row))
        {
            var values = new Dictionary<string, decimal>(StringComparer.Ordinal);
            decimal subtotal = 0;
            foreach (var cell in group)
            {
                token.ThrowIfCancellationRequested();
                values[cell.Column] = values.GetValueOrDefault(cell.Column) + cell.Value;
                columns[cell.Column] = columns.GetValueOrDefault(cell.Column) + cell.Value;
                subtotal += cell.Value;
            }
            rows.Add(new(group.Key, values, subtotal));
            GrandTotal += subtotal;
        }
        Rows = rows;
        ColumnTotals = columns;
    }

    internal IEnumerable<Cell> WithTotals()
    {
        var pivot = ColumnTotals.Keys.Any(key => key.Length > 0);
        foreach (var row in Rows)
        {
            foreach (var (column, value) in row.Values) yield return new(row.Label, column, value);
            if (pivot) yield return new(row.Label, "Subtotal", row.Total);
        }
        if (pivot)
            foreach (var (column, value) in ColumnTotals) yield return new("Column total", column, value);
        yield return new("Total", "", GrandTotal);
    }
}

public static class Renderer
{
    static readonly string[] Headers = ["Group", "Column", "Value"];

    static IEnumerable<string[]> Lines(Cell[] cells, CancellationToken token)
    {
        foreach (var cell in new PivotSummary(cells, token).WithTotals())
        {
            token.ThrowIfCancellationRequested();
            yield return [cell.Row, cell.Column, cell.Value.ToString("0.00", CultureInfo.InvariantCulture)];
        }
    }

    static string Html(IEnumerable<string[]> lines)
    {
        var html = new StringBuilder("""
            <meta charset="utf-8">
            <style>
              table { width:100%; border-collapse:collapse }
              td { padding:4px; border:1px solid #ccc; overflow-wrap:anywhere }
              td:last-child { text-align:right }
              tr:first-child { font-weight:bold }
            </style>
            <table>
            """);
        foreach (var row in lines.Prepend(Headers))
        {
            html.Append("<tr>");
            foreach (var value in row) html.Append("<td>").Append(WebUtility.HtmlEncode(value)).Append("</td>");
            html.Append("</tr>");
        }
        return html.Append("</table>").ToString();
    }

    public static async Task<ExportFile> ExportPdfAsync(Cell[] cells, HtmlPdf renderer, CancellationToken token = default)
    {
        var html = Html(Lines(cells, token));
        return new(await renderer.Render(html, token), "report.pdf", "application/pdf");
    }

    public static ExportFile Export(Cell[] cells, string format, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var lines = Lines(cells, token);
        if (format == "xlsx")
        {
            using var output = new MemoryStream();
            TabularFile.WriteTo(output, Headers, lines, ExportFormat.Xlsx, token);
            return new(output.ToArray(), "report.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        }
        return format switch
        {
            "pdf" => new(TextPdf.Render(lines.Prepend(Headers).Select(row => string.Join(" | ", row)), token: token), "report.pdf", "application/pdf"),
            "html" => new(Encoding.UTF8.GetBytes(Html(lines)), "report.html", "text/html"),
            _ => throw new ArgumentException("Unsupported export format.")
        };
    }
}
