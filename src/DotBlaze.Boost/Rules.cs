using System.ComponentModel;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace DotBlaze.Boost;

/// <summary>Project rules in <c>.ai/rules</c>: one file an area, with the globs it applies to, and an index of them.</summary>
public sealed partial class RuleTools(IHostEnvironment environment)
{
    static readonly Lock Gate = new();

    [McpServerTool(Name = "record-rule", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Record a lasting rule of this project in .ai/rules, for every future session and teammate. Use it when the user asks you to remember something, or corrects you in a way that will apply again. Not for things that hold for one task.")]
    public string RecordRule([Description("The files it applies to, relative to the application, e.g. app/Models/** or **")] string glob,
        [Description("A short title")] string title, [Description("The rule, and why it exists")] string note)
    {
        (glob, title, note) = (glob.Trim().TrimStart('/'), OneLine().Replace(title, " ").Trim(), note.Trim());
        if (glob.Length == 0 || title.Length == 0 || note.Length == 0) throw new McpException("glob, title, and note are required.");
        if (glob.Split('/').Contains("..") || glob.AsSpan().IndexOfAny("\r\n|\"") >= 0) throw new McpException("The glob must stay inside the application.");
        var root = Path.Combine(environment.ContentRootPath, ".ai", "rules");
        lock (Gate)
        {
            Directory.CreateDirectory(root);
            var file = Files(root).FirstOrDefault(f => Globs(f).Contains(glob));
            if (file is null)
            {
                var name = NotName().Replace(glob.Replace("*", ""), "-").Trim('-').ToLowerInvariant();
                file = Path.Combine(root, (name.Length == 0 ? "general" : name == "index" ? "index-rules" : name) + ".md");
                for (var i = 2; File.Exists(file); i++) file = Path.Combine(root, $"{name}-{i}.md");
                File.WriteAllText(file, $"---\npaths:\n  - \"{glob}\"\n---\n\n# Rules for {glob}\n");
            }
            var text = File.ReadAllText(file).ReplaceLineEndings("\n").TrimEnd() + "\n";
            // The same title again replaces the rule.
            var old = Regex.Match(text, $@"^## {Regex.Escape(title)}\n.*?(?=^## |\z)", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.IgnoreCase);
            // A heading in the note would look like the next rule.
            var rule = $"## {title}\n\n{RuleHeading().Replace(note.ReplaceLineEndings("\n"), "### ")}\n";
            text = old.Success ? text[..old.Index] + rule + (old.Index + old.Length < text.Length ? "\n" : "") + text[(old.Index + old.Length)..] : text + "\n" + rule;
            File.WriteAllText(file, text);
            WriteIndex(root);
            return $"Recorded in .ai/rules/{Path.GetFileName(file)}.";
        }
    }

    static IEnumerable<string> Files(string root) => Directory.EnumerateFiles(root, "*.md").Where(f => Path.GetFileName(f) != "index.md").Order(StringComparer.Ordinal);

    static List<string> Globs(string file)
    {
        var match = FrontMatter().Match(File.ReadAllText(file));
        return match.Success ? Item().Matches(match.Groups[1].Value).Select(m => m.Groups[1].Value.Trim().Trim('"', '\'')).ToList() : [];
    }

    internal static void WriteIndex(string root)
    {
        if (!Directory.Exists(root)) return;
        var text = new StringBuilder("""
            # Project Rules Index

            Before planning or editing, find the rows whose globs match the file's path and read those rule files.

            | Applies to | Rule file |
            | --- | --- |

            """.ReplaceLineEndings("\n"));
        foreach (var file in Files(root)) text.Append($"| {string.Join(", ", Globs(file) is { Count: > 0 } globs ? globs : ["**"])} | .ai/rules/{Path.GetFileName(file)} |\n");
        File.WriteAllText(Path.Combine(root, "index.md"), text.ToString());
    }

    [GeneratedRegex(@"\s+")] private static partial Regex OneLine();
    [GeneratedRegex(@"[^A-Za-z0-9]+")] private static partial Regex NotName();
    [GeneratedRegex(@"\A---\r?\n(.*?)\r?\n---", RegexOptions.Singleline)] private static partial Regex FrontMatter();
    [GeneratedRegex(@"^\s*-\s+(.+?)\s*$", RegexOptions.Multiline)] private static partial Regex Item();
    [GeneratedRegex(@"^##? ", RegexOptions.Multiline)] private static partial Regex RuleHeading();
}
