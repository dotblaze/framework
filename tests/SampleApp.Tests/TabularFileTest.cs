using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using DotBlaze.Excel;

namespace SampleApp.Tests;

/// <summary>Imports read files that users upload: the cost must follow the size of the file, whatever its contents.</summary>
public class TabularFileTest
{
    const string Main = "xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"";

    static CsvData Csv(string text) => TabularFile.ReadCsv(new MemoryStream(Encoding.UTF8.GetBytes(text)));

    static MemoryStream Workbook(string sheet, string? shared = null)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string xml)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(xml);
            }
            Add("xl/worksheets/sheet1.xml", sheet);
            if (shared is not null) Add("xl/sharedStrings.xml", shared);
        }
        stream.Position = 0;
        return stream;
    }

    static string Repeat(string s, int n) => new StringBuilder(s.Length * n).Insert(0, s, n).ToString();

    [Fact]
    public void Csv_fields_can_be_quoted_and_span_lines()
    {
        var data = Csv("Name,Note\r\n\r\n\"A, \"\"B\"\"\",\"one\r\ntwo\"\n plain ,in\"side\n   \n,\nlast,\"\"");
        Assert.Equal(["Name", "Note"], data.Headers);
        Assert.Equal([["A, \"B\"", "one\r\ntwo"], [" plain ", "in\"side"], ["", ""], ["last", ""]], data.Rows);
        foreach (var malformed in new[] { "A\n\"open", "A\n\"x\"y", "\"A" })
            Assert.Contains("Invalid CSV quoting", Assert.Throws<FormatException>(() => Csv(malformed)).Message);
        Assert.Contains("near line 3", Assert.Throws<FormatException>(() => Csv("A\nx\n\"y\nz")).Message);
    }

    [Fact]
    public void An_unclosed_quote_over_many_lines_takes_linear_time()
    {
        var clock = Stopwatch.StartNew();
        Assert.Throws<FormatException>(() => Csv("\"" + Repeat("a\n", 2_500_000)));   // the 5 MB a panel import allows
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"Took {clock.Elapsed}.");
    }

    [Fact]
    public void Xlsx_reads_shared_and_inline_strings()
    {
        var data = TabularFile.ReadXlsx(Workbook(
            $"<worksheet {Main}><sheetData><row><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"B1\" t=\"inlineStr\"><is><t>Note</t></is></c></row>" +
            "<row><c r=\"B2\" t=\"s\"><v>1</v></c></row></sheetData></worksheet>",
            $"<sst {Main}><si><t>Name</t></si><si><r><t>rich </t></r><r><t>text</t></r></si></sst>"));
        Assert.Equal(["Name", "Note"], data.Headers);
        Assert.Equal(["", "rich text"], Assert.Single(data.Rows));
    }

    [Fact]
    public void Xlsx_with_nested_elements_is_rejected_at_once()
    {
        var sheet = $"<worksheet {Main}><sheetData><row><c><v>A</v></c></row></sheetData></worksheet>";
        var strings = Workbook(sheet, $"<sst {Main}>{Repeat("<si>", 5000)}{new string('a', 7_000_000)}{Repeat("</si>", 5000)}</sst>");
        var deep = Workbook($"<worksheet {Main}>{Repeat("<a>", 1_000_000)}{Repeat("</a>", 1_000_000)}</worksheet>");
        var clock = Stopwatch.StartNew();
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<FormatException>(() => TabularFile.ReadXlsx(strings));
        Assert.Throws<FormatException>(() => TabularFile.ReadXlsx(deep));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"Took {clock.Elapsed}.");
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 100_000_000);

        // Within the depth limit, a string nested in another is not a shared string of its own.
        var few = Workbook(sheet.Replace("<c><v>A</v>", "<c t=\"s\"><v>1</v>"), $"<sst {Main}><si><si><t>A</t></si></si></sst>");
        Assert.Contains("Invalid shared string", Assert.Throws<FormatException>(() => TabularFile.ReadXlsx(few)).Message);
    }
}
