using System.ComponentModel;
using System.Text;
using System.Text.RegularExpressions;
using ModelContextProtocol.Server;

namespace DotBlaze.Boost;

/// <summary>Full text search (BM25) over the sections of the documentation inside this package.</summary>
internal static partial class DocsIndex
{
    internal sealed record Section(string Page, string Title, string Anchor, string Text, Dictionary<string, int> Words, int Length);

    static readonly Lazy<(List<Section> Sections, Dictionary<string, int> Documents, double Average)> Index = new(Build);

    static (List<Section>, Dictionary<string, int>, double) Build()
    {
        var sections = new List<Section>();
        var assembly = typeof(DocsIndex).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("docs/", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            sections.AddRange(Split(name["docs/".Length..^".md".Length], reader.ReadToEnd()));
        }
        var documents = new Dictionary<string, int>();
        foreach (var word in sections.SelectMany(s => s.Words.Keys)) documents[word] = documents.GetValueOrDefault(word) + 1;
        return (sections, documents, sections.Average(s => (double)s.Length));
    }

    internal static IEnumerable<Section> Split(string page, string markdown)
    {
        var (title, path, anchor, fence) = (page, page, "", false);
        var text = new StringBuilder();
        foreach (var line in markdown.Split('\n'))
        {
            if (line.StartsWith("```", StringComparison.Ordinal)) fence = !fence;
            if (!fence && Anchor().Match(line) is { Success: true } a)
            {
                if (Make() is { } section) yield return section;
                anchor = a.Groups[1].Value;
                continue;
            }
            if (!fence && Heading().Match(line) is { Success: true } h)
            {
                if (Make() is { } section) yield return section;
                if (h.Groups[1].Length == 1) title = path = h.Groups[2].Value; else path = $"{title} > {h.Groups[2].Value}";
                continue;
            }
            text.Append(line).Append('\n');
        }
        if (Make() is { } last) yield return last;

        Section? Make()
        {
            var body = text.ToString().Trim();
            text.Clear();
            // The table of contents would match every word of its page.
            if (body.Length == 0 || body.Split('\n').All(l => l.TrimStart().StartsWith("- [", StringComparison.Ordinal))) return null;
            var words = new Dictionary<string, int>();
            var length = 0;
            // A word in the heading says more about the section than one in its text.
            foreach (var (source, weight) in new[] { (path + " " + page, 6), (body, 1) })
                foreach (var word in Words(source)) { words[word] = words.GetValueOrDefault(word) + weight; length++; }
            return new Section(page, path, anchor, body, words, length);
        }
    }

    internal static IEnumerable<string> Words(string text)
    {
        foreach (Match match in Word().Matches(text))
        {
            var word = match.Value.ToLowerInvariant();
            yield return Stem(word);
            // RefreshDatabase is also found by "refresh" and "database".
            var parts = Hump().Split(match.Value).Where(p => p.Length > 2).ToArray();
            if (parts.Length > 1) foreach (var part in parts) yield return Stem(part.ToLowerInvariant());
        }
    }

    static string Stem(string word) => word.Length > 4 && word.EndsWith("ies", StringComparison.Ordinal) ? word[..^3] + "y"
        : word.Length > 3 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal) ? word[..^1] : word;

    public static List<Section> Search(IEnumerable<string> queries, int count)
    {
        var (sections, documents, average) = Index.Value;
        var ranked = queries.Select(q => Words(q).Distinct().Where(documents.ContainsKey).ToArray()).Where(q => q.Length > 0)
            .Select(words => sections.Select(s => (Section: s, Score: words.Sum(w => s.Words.TryGetValue(w, out var n)
                    ? Math.Log(1 + (sections.Count - documents[w] + 0.5) / (documents[w] + 0.5)) * n * 2.2 / (n + 1.2 * (0.25 + 0.75 * s.Length / average)) : 0)))
                .Where(r => r.Score > 0).OrderByDescending(r => r.Score).Take(count).Select(r => r.Section).ToList()).ToList();
        // One result of every query in turn, so that each query is answered.
        return Enumerable.Range(0, count).SelectMany(i => ranked.Where(r => i < r.Count).Select(r => r[i])).Distinct().Take(count).ToList();
    }

    [GeneratedRegex("^<a name=\"([^\"]+)\"></a>")] private static partial Regex Anchor();
    [GeneratedRegex("^(#{1,4}) (.+?)\\s*$")] private static partial Regex Heading();
    [GeneratedRegex("[A-Za-z0-9_]{2,}")] private static partial Regex Word();
    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])|_")] private static partial Regex Hump();
}

public sealed class DocsTools
{
    [McpServerTool(Name = "search-docs", ReadOnly = true, OpenWorld = false)]
    [Description("Search the DotBlaze documentation of the installed version. Use it before writing code against a DotBlaze API. Pass several short queries about the topic, e.g. [\"validation rules\", \"form request\"]; package names are not needed.")]
    public string SearchDocs(
        [Description("Short queries, words rather than sentences")] string[] queries,
        [Description("Stop after about this many tokens of text (1000-20000)")] int tokenLimit = 4000)
    {
        var found = DocsIndex.Search(queries.Take(10), 30);
        if (found.Count == 0) return "Nothing found. Try other or fewer words.";
        var (text, limit) = (new StringBuilder(), Math.Clamp(tokenLimit, 1000, 20000) * 4);   // about 4 characters a token
        foreach (var section in found)
        {
            var part = $"# {section.Title}\nPage: {section.Page}{(section.Anchor.Length > 0 ? "#" + section.Anchor : "")}\n\n{section.Text}\n\n---\n\n";
            if (text.Length > 0 && text.Length + part.Length > limit) continue;
            text.Append(part.Length > limit ? part[..limit] + "\n[cut]\n" : part);
        }
        return text.ToString().TrimEnd('\n', '-');
    }
}
