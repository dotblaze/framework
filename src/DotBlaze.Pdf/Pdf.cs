using System.Text;

namespace DotBlaze.Pdf;

/// <summary>Plain text with the standard PDF Courier font. No HTML interpreter, external resources or font files.</summary>
public static class TextPdf
{
    public static bool SupportsLine(string line) => line.All(c => c <= 255 && !char.IsControl(c));

    public static byte[] Render(IEnumerable<string> lines, int width = 595, int height = 842, int margin = 36, CancellationToken token = default)
    {
        if (width is < 100 or > 3000 || height is < 100 or > 3000 || margin < 0 || margin > (Math.Min(width, height) - 16) / 2)
            throw new ArgumentOutOfRangeException(nameof(margin));
        using var output = new MemoryStream();
        void Write(string value) => output.Write(Encoding.Latin1.GetBytes(value));
        var offsets = new SortedDictionary<int, long>();
        void Object(int id, string body)
        {
            offsets.Add(id, output.Position);
            Write($"{id} 0 obj\n{body}\nendobj\n");
        }
        IEnumerable<string> Wrap()
        {
            var columns = (width - 2 * margin) / 6;
            foreach (var line in lines)
            {
                token.ThrowIfCancellationRequested();
                if (!SupportsLine(line)) throw new ArgumentException("Use single-line Latin-1 text.");
                for (var i = 0; i < Math.Max(1, line.Length); i += columns)
                    yield return line.Substring(i, Math.Min(columns, line.Length - i));
            }
        }
        Write("%PDF-1.4\n");
        Object(1, "<< /Type /Catalog /Pages 2 0 R >>");
        Object(3, "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>");
        var kids = new List<string>();
        foreach (var page in Wrap().DefaultIfEmpty("").Chunk((height - 2 * margin) / 14))
        {
            var id = 4 + kids.Count * 2;
            kids.Add($"{id} 0 R");
            Object(id, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {width} {height}] /Resources << /Font << /F1 3 0 R >> >> /Contents {id+1} 0 R >>");
            var body = new StringBuilder($"BT /F1 10 Tf 14 TL {margin} {height-margin-10} Td\n");
            foreach (var line in page)
                body.Append('(').Append(line.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)")).Append(") Tj T*\n");
            body.Append("ET\n");
            Object(id + 1, $"<< /Length {body.Length} >>\nstream\n{body}endstream");
        }
        Object(2, $"<< /Type /Pages /Count {kids.Count} /Kids [{string.Join(" ", kids)}] >>");
        var start = output.Position;
        Write($"xref\n0 {offsets.Count+1}\n0000000000 65535 f \n");
        foreach (var offset in offsets.Values) Write($"{offset:0000000000} 00000 n \n");
        Write($"trailer\n<< /Size {offsets.Count+1} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n");
        return output.ToArray();
    }
}
