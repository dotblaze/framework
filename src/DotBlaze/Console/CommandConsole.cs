using System.Globalization;
using System.Text;

namespace DotBlaze;

/// <summary>Pass a null reader for non-interactive execution or a StringReader for scripted tests.</summary>
public sealed class CommandConsole(TextReader? input, TextWriter output, CancellationToken stop = default, int width = 80, bool terminal = false)
{
    internal static readonly AsyncLocal<bool> Batch = new();

    public async Task<string> Ask(string question, string? fallback = null, Func<string, bool>? valid = null)
    {
        stop.ThrowIfCancellationRequested();
        if (input is null)
            return fallback is not null && (valid?.Invoke(fallback) ?? true) ? fallback
                : throw new CommandInputException("Interactive input required: " + question);
        while (true)
        {
            output.Write(question + (fallback is null ? " " : $" [{fallback}] "));
            await output.FlushAsync(stop);
            var answer = (await input.ReadLineAsync(stop) ?? throw new CommandInputException("Input closed.")).Trim();
            if (answer.Length == 0) answer = fallback ?? "";
            if (valid?.Invoke(answer) ?? answer.Length > 0) return answer;
            output.WriteLine("Invalid choice. Try again.");
        }
    }

    public async Task<bool> Confirm(string question) =>
        (await Ask(question + " (y/n)", "n", s => s.ToLowerInvariant() is "y" or "yes" or "n" or "no")).ToLowerInvariant() is "y" or "yes";

    public async Task<string> Select(string question, params string[] choices)
    {
        if (choices.Length == 0) throw new ArgumentException("At least one choice is required.");
        for (var i = 0; i < choices.Length; i++) output.WriteLine($"{i + 1}. {choices[i]}");
        var answer = await Ask(question, valid: s => int.TryParse(s, out var n) && n > 0 && n <= choices.Length);
        return choices[int.Parse(answer) - 1];
    }

    public void Table(string[] headers, IEnumerable<string[]> rows)
    {
        if (headers.Length == 0) throw new ArgumentException("Headers are required.");
        var size = Math.Max(1, (width + 3) / headers.Length - 3);
        void Row(string[] cells)
        {
            if (cells.Length != headers.Length) throw new ArgumentException("Column count mismatch.");
            output.WriteLine(string.Join(" | ", cells.Select(cell => Fit(cell, size))).TrimEnd());
        }
        Row(headers);
        Row(headers.Select(_ => new string('-', size)).ToArray());
        foreach (var row in rows) { stop.ThrowIfCancellationRequested(); Row(row); }
    }

    static string Fit(string text, int size)
    {
        var value = new StringBuilder();
        var elements = StringInfo.GetTextElementEnumerator(text);
        int used = 0, last = 0, previous = 0;
        while (elements.MoveNext())
        {
            var s = elements.GetTextElement();
            int code = char.ConvertToUtf32(s, 0);
            var columns = code is >= 0x2e80 and <= 0xa4cf or >= 0xac00 and <= 0xd7a3 or >= 0x1f000 ? 2 : 1;
            if (used + columns > size)
            {
                if (used == size) { value.Length = last; used = previous; }
                value.Append('…'); used++; break;
            }
            last = value.Length; previous = used;
            value.Append(char.IsControl(s[0]) ? " " : s);
            used += columns;
        }
        return value.Append(' ', size - used).ToString();
    }

    public CommandProgress Progress(string label, int? total = null) => new(output, label, total, terminal, stop);
}

public sealed class CommandProgress : IDisposable
{
    readonly TextWriter output;
    readonly string label;
    readonly int? total;
    readonly bool terminal;
    readonly CancellationToken stop;
    int current;
    bool done;

    internal CommandProgress(TextWriter output, string label, int? total, bool terminal, CancellationToken stop)
    {
        if (total is <= 0) throw new ArgumentOutOfRangeException(nameof(total));
        (this.output, this.label, this.total, this.terminal, this.stop) = (output, label, total, terminal, stop);
    }

    public void Advance(int count = 1)
    {
        stop.ThrowIfCancellationRequested();
        if (done || count < 0 || (long)current + count > (total ?? int.MaxValue)) throw new InvalidOperationException("Invalid progress.");
        current += count;
        var bar = total is int n ? $"[{new string('#', (int)(current * 20L / n)).PadRight(20)}] {current}/{n}" : current.ToString();
        if (terminal) output.Write($"\r{label} {bar}");
        else output.WriteLine($"{label} {bar}");
    }
    public void Complete()
    {
        if (total is int n && current != n) throw new InvalidOperationException("Progress is incomplete.");
        Finish("done");
    }
    void Finish(string status)
    {
        if (done) return;
        done = true;
        if (terminal) output.WriteLine();
        output.WriteLine($"{label}: {status} ({current})");
    }
    public void Dispose() => Finish("stopped");
}
