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

public static class Renderer
{
    public static ExportFile Export(Cell[] cells, string format, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        IEnumerable<Cell> WithTotals()
        {
            foreach (var group in cells.GroupBy(c => c.Row))
            {
                token.ThrowIfCancellationRequested();
                foreach (var cell in group) yield return cell;
                if (group.Count() > 1) yield return new(group.Key, "Subtotal", group.Sum(c => c.Value));
            }
            yield return new("Total", "", cells.Sum(c => c.Value));
        }
        string[] headers = ["Group", "Column", "Value"];
        var lines = WithTotals()
            .Select(c => new[] { c.Row, c.Column, c.Value.ToString("0.00", CultureInfo.InvariantCulture) });
        var table = new[] { headers }.Concat(lines);
        if (format == "xlsx")
        {
            using var output = new MemoryStream();
            TabularFile.WriteTo(output, headers, lines, ExportFormat.Xlsx, token);
            return new(output.ToArray(), "report.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        }
        return format switch
        {
            "pdf" => new(TextPdf.Render(table.Select(row => string.Join(" | ", row)), token: token), "report.pdf", "application/pdf"),
            "html" => new(Encoding.UTF8.GetBytes("<table>" + string.Concat(table.Select(row => "<tr>" +
                string.Concat(row.Select(v => $"<td>{WebUtility.HtmlEncode(v)}</td>")) + "</tr>")) + "</table>"), "report.html", "text/html"),
            _ => throw new ArgumentException("Unsupported export format.")
        };
    }
}
