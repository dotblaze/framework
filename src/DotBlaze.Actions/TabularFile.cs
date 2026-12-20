using DotBlaze.Actions.Exports;

namespace DotBlaze.Actions;

public sealed record CsvData(IReadOnlyList<string> Headers, IReadOnlyList<string[]> Rows);

public static class TabularFile
{
    public static CsvData ReadCsv(Stream stream, int maximumRows = 1000)
    {
        var data = Excel.TabularFile.ReadCsv(stream, maximumRows);
        return new(data.Headers, data.Rows);
    }

    public static ExportFile Write(string name, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows, ExportFormat format)
    {
        var file = Excel.TabularFile.Write(name, headers, rows, (Excel.ExportFormat)format);
        return new(file.Content, file.Name, file.ContentType);
    }
}
