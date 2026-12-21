using System.Text;

namespace DotBlaze.Excel;

/// <summary>
/// Reads comma-separated records in one pass, so the time is linear in the size of the file whatever its quoting. A quoted
/// field may span lines; blank lines between records are skipped.
/// </summary>
internal sealed class CsvReader(TextReader reader)
{
    int line = 1;

    /// <summary>The next record's fields, or null at the end.</summary>
    public string[]? Read()
    {
        while (reader.Peek() >= 0)
        {
            var start = line;
            var fields = new List<string>();
            bool more;
            do more = Field(fields, start); while (more);
            if (fields is not [var only] || !string.IsNullOrWhiteSpace(only) || quoted) return [.. fields];
        }
        return null;
    }

    bool quoted;   // the last field read had quotes

    /// <summary>Reads one field and what ends it. True when a comma follows, so the record has another field.</summary>
    bool Field(List<string> fields, int start)
    {
        var text = new StringBuilder();
        quoted = false;
        int c;
        while ((c = reader.Peek()) is not ('"' or ',' or '\r' or '\n' or < 0) && char.IsWhiteSpace((char)c)) text.Append((char)reader.Read());
        if (c == '"')
        {
            quoted = true;
            text.Clear();
            reader.Read();
            while (true)
            {
                if ((c = reader.Read()) < 0) throw Malformed(start);
                if (c == '"')
                {
                    if (reader.Peek() != '"') break;
                    reader.Read();
                }
                else if (c == '\n' || c == '\r' && reader.Peek() != '\n') line++;
                text.Append((char)c);
            }
            while ((c = reader.Peek()) is not (',' or '\r' or '\n' or < 0))
            {
                if (!char.IsWhiteSpace((char)c)) throw Malformed(start);
                reader.Read();
            }
        }
        else
            while ((c = reader.Peek()) is not (',' or '\r' or '\n' or < 0)) text.Append((char)reader.Read());

        fields.Add(text.ToString());
        reader.Read();
        if (c == ',') return true;
        if (c == '\r' && reader.Peek() == '\n') reader.Read();
        line++;
        return false;
    }

    static FormatException Malformed(int line) => new($"Invalid CSV quoting near line {line}.");
}
