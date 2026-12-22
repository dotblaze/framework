using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace DotBlaze.Excel;

public sealed record ImportFailure(int Row, string[] Values, string Error);

public static partial class TabularFile
{
    // A worksheet needs about ten levels. Loading XML gets quadratically slower with its depth.
    const int MaximumXmlDepth = 32;

    public static IEnumerable<ImportFailure> Import(CsvData data, Func<IReadOnlyDictionary<string, string>, string?> save)
    {
        for (var i = 0; i < data.Rows.Count; i++)
        {
            var row = data.Rows[i];
            if (save(data.Headers.Zip(row).ToDictionary(x => x.First, x => x.Second)) is { } error)
                yield return new(i + 2, row, error);
        }
    }

    public static CsvData ReadXlsx(Stream stream, int maximumRows = 1000, int maximumBytes = 8 * 1024 * 1024)
    {
        if (!stream.CanSeek || stream.Length > maximumBytes) throw new FormatException("Workbook too large or not buffered.");
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, true);
        if (zip.Entries.Count > 256 || zip.Entries.Sum(e => e.Length) > maximumBytes)
            throw new FormatException("Workbook extraction limit exceeded.");
        XDocument Load(ZipArchiveEntry entry)
        {
            using (var check = Open(entry))
                while (check.Read())
                    if (check.Depth > MaximumXmlDepth) throw new FormatException("Workbook XML is nested too deeply.");
            using var reader = Open(entry);
            return XDocument.Load(reader);
        }
        XmlReader Open(ZipArchiveEntry entry) => XmlReader.Create(entry.Open(),
            new() { DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = maximumBytes, CloseInput = true });
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var shared = zip.GetEntry("xl/sharedStrings.xml") is { } strings
            ? Load(strings).Elements(ns + "sst").Elements(ns + "si").Select(s => s.Value).ToArray() : [];
        var sheet = Load(zip.GetEntry("xl/worksheets/sheet1.xml") ?? throw new FormatException("Missing first worksheet."));
        var rows = new List<string[]>();
        string[]? headers = null;
        foreach (var row in sheet.Elements(ns + "worksheet").Elements(ns + "sheetData").Elements(ns + "row"))
        {
            var fields = new List<string>();
            foreach (var cell in row.Elements(ns + "c"))
            {
                if (cell.Element(ns + "f") != null) throw new FormatException("Formula cells are unsupported.");
                var index = 0;
                if (cell.Attribute("r") is { } address)
                    foreach (var c in address.Value.TakeWhile(char.IsAsciiLetterUpper))
                        if ((index = index * 26 + c - 'A' + 1) > 100) throw new FormatException("Too many columns.");
                if (index > 0 && index <= fields.Count || fields.Count == 100) throw new FormatException("Invalid column.");
                while (fields.Count < index - 1) fields.Add("");
                var value = cell.Element(ns + "v")?.Value ?? cell.Element(ns + "is")?.Value ?? "";
                fields.Add((string?)cell.Attribute("t") == "s"
                    ? int.TryParse(value, out var i) && i >= 0 && i < shared.Length ? shared[i] : throw new FormatException("Invalid shared string.")
                    : value);
            }
            if (headers is null)
            {
                headers = fields.ToArray();
                if (headers.Length == 0 || headers.Any(string.IsNullOrWhiteSpace) || headers.Distinct(StringComparer.OrdinalIgnoreCase).Count() != headers.Length)
                    throw new FormatException("Use unique non-empty headers.");
                continue;
            }
            if (rows.Count >= maximumRows || fields.Count > headers.Length) throw new FormatException("Worksheet exceeds row or column limit.");
            while (fields.Count < headers.Length) fields.Add("");
            rows.Add(fields.ToArray());
        }
        return new(headers ?? throw new FormatException("Empty workbook."), rows);
    }
}
