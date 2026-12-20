using System.IO.Compression;
using System.Text;
using System.Xml;
using Microsoft.VisualBasic.FileIO;


namespace DotBlaze.Excel;

public sealed record CsvData(IReadOnlyList<string> Headers, IReadOnlyList<string[]> Rows);

public static partial class TabularFile
{
    public static CsvData ReadCsv(Stream stream, int maximumRows = 1000)
    {
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        using var parser = new TextFieldParser(reader) { HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false };
        parser.SetDelimiters(",");
        try
        {
            var headers = parser.ReadFields() ?? throw new FormatException("The CSV is empty.");
            if (headers.Length > 100 || headers.Any(string.IsNullOrWhiteSpace) || headers.Distinct(StringComparer.OrdinalIgnoreCase).Count() != headers.Length)
                throw new FormatException("Use at most 100 unique, non-empty column headers.");
            var rows = new List<string[]>();
            while (!parser.EndOfData)
            {
                if (rows.Count >= maximumRows) throw new FormatException($"Import at most {maximumRows} rows per file.");
                var row = parser.ReadFields()!;
                if (row.Length != headers.Length) throw new FormatException($"Row {rows.Count + 2} does not match the column count.");
                rows.Add(row);
            }
            return new(headers, rows);
        }
        catch (MalformedLineException e) { throw new FormatException($"Invalid CSV quoting near line {e.LineNumber}.", e); }
        catch (DecoderFallbackException e) { throw new FormatException("Upload a UTF-8 CSV file.", e); }
    }
    public static ExportFile Write(string name, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows, ExportFormat format)
    {
        using var output = new MemoryStream();
        WriteTo(output, headers, rows, format);
        return format == ExportFormat.Csv
            ? new(output.ToArray(), name + ".csv", "text/csv; charset=utf-8")
            : new(output.ToArray(), name + ".xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }

    public static void WriteTo(Stream output, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows,
        ExportFormat format, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (format == ExportFormat.Csv)
        {
            using var writer = new StreamWriter(output, new UTF8Encoding(true), 16384, leaveOpen: true);
            foreach (var row in new[] { headers }.Concat(rows))
            {
                token.ThrowIfCancellationRequested();
                writer.WriteLine(string.Join(",", row.Select(CsvCell)));
            }
            return;
        }
        if (format != ExportFormat.Xlsx) throw new ArgumentException("Choose CSV or XLSX.");
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            Add(zip, "[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/></Types>");
            Add(zip, "_rels/.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            Add(zip, "xl/workbook.xml", "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Records\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Add(zip, "xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
            using var sheet = zip.CreateEntry("xl/worksheets/sheet1.xml").Open();
            using var xml = XmlWriter.Create(sheet, new XmlWriterSettings { Encoding = new UTF8Encoding(false), CloseOutput = false });
            const string ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            xml.WriteStartElement("worksheet", ns); xml.WriteStartElement("sheetData", ns);
            foreach (var row in new[] { headers }.Concat(rows))
            {
                token.ThrowIfCancellationRequested();
                xml.WriteStartElement("row", ns);
                foreach (var value in row)
                {
                    // Inline strings deliberately prevent spreadsheet formula execution.
                    xml.WriteStartElement("c", ns); xml.WriteAttributeString("t", "inlineStr"); xml.WriteStartElement("is", ns); xml.WriteStartElement("t", ns);
                    xml.WriteAttributeString("xml", "space", null, "preserve");
                    xml.WriteString(string.Concat(value.EnumerateRunes().Where(r => r.Value is 9 or 10 or 13 || r.Value >= 32 && r.Value is not (65534 or 65535)).Select(r => r.ToString())));
                    xml.WriteEndElement(); xml.WriteEndElement(); xml.WriteEndElement();
                }
                xml.WriteEndElement();
            }
            xml.WriteEndElement(); xml.WriteEndElement();
        }
    }
    static string CsvCell(string value)
    {
        var trimmed = value.TrimStart();
        if (trimmed.Length > 0 && "=+-@".Contains(trimmed[0]) || value.StartsWith('\t') || value.StartsWith('\r')) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
    static void Add(ZipArchive zip, string path, string content)
    { using var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false)); writer.Write(content); }
}
