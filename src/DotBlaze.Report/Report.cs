using System.Globalization;
using System.Net;
using System.Text;
using DotBlaze.Excel;
using DotBlaze.Pdf;

namespace DotBlaze.Report;

public sealed record Definition(string Group, string? Filter = null, string Measure = "sum", int Version = 1);
public sealed record Cell(string Row, string Column, decimal Value);

public sealed class Dataset<T>(Func<Task<IEnumerable<T>>> authorizedRows, Dictionary<string, Func<T, string?>> dimensions,
    Func<T, decimal> amount, int limit = 10000)
{
    public async Task<Cell[]> Pivot(Definition definition, string? column = null, int maxCells = 1000, CancellationToken token = default)
    {
        if (definition.Version != 1 || definition.Measure is not ("sum" or "count") ||
            !dimensions.TryGetValue(definition.Group, out var group) || column != null && !dimensions.ContainsKey(column))
            throw new ArgumentException("Unsupported report definition.");
        Dictionary<(string Row, string Column), decimal> cells = [];
        HashSet<string> rows = [], columns = [];
        var count = 0;
        foreach (var item in await authorizedRows())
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
        string[] headers = ["Group", "Column", "Value"];
        var lines = cells.Append(new("Total", "", cells.Sum(c => c.Value)))
            .Select(c => new[] { c.Row, c.Column, c.Value.ToString("0.00", CultureInfo.InvariantCulture) }).ToArray();
        var table = new[] { headers }.Concat(lines);
        return format switch
        {
            "xlsx" => TabularFile.Write("report", headers, lines, ExportFormat.Xlsx),
            "pdf" => new(TextPdf.Render(table.Select(row => string.Join(" | ", row)), token: token), "report.pdf", "application/pdf"),
            "html" => new(Encoding.UTF8.GetBytes("<table>" + string.Concat(table.Select(row => "<tr>" +
                string.Concat(row.Select(v => $"<td>{WebUtility.HtmlEncode(v)}</td>")) + "</tr>")) + "</table>"), "report.html", "text/html"),
            _ => throw new ArgumentException("Unsupported export format.")
        };
    }
}
