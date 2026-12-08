namespace DotBlaze.Forms.Components;

public enum CodeEditorLanguage { Cpp, Css, Go, Html, Java, JavaScript, Json, Markdown, Php, Python, Sql, Xml, Yaml }

/// <summary>A CodeMirror editor. Plain text by default; language highlighting never executes the code.</summary>
public sealed class CodeEditor : Field<CodeEditor>
{
    CodeEditor(string name) : base(name) { InputType = "code"; }
    public static CodeEditor Make(string name) => new(name);
    public string? LanguageName { get; private set; }
    public bool IsWrapped { get; private set; }
    public string LoadingPlaceholderText { get; private set; } = "Loading code editor...";
    Func<IReadOnlyDictionary<string, string>, string?>? languageResolver;
    public CodeEditor Language(CodeEditorLanguage language) => Language(language.ToString());
    public CodeEditor Language(string? language) { LanguageName = CheckLanguage(language); languageResolver = null; return this; }
    public CodeEditor Language(Func<IReadOnlyDictionary<string, string>, string?> language) { languageResolver = language; return this; }
    public string? ResolveLanguage(IReadOnlyDictionary<string, string> state) => languageResolver is null ? LanguageName : CheckLanguage(languageResolver(state));
    public CodeEditor Wrap(bool enabled = true) { IsWrapped = enabled; return this; }
    public CodeEditor LoadingPlaceholder(string? text) { LoadingPlaceholderText = text ?? "Loading code editor..."; return this; }
    static string? CheckLanguage(string? language)
    {
        if (string.IsNullOrWhiteSpace(language)) return null;
        var name = language.Trim().ToLowerInvariant();
        if (name == "c++") return "cpp";
        if (Enum.GetNames<CodeEditorLanguage>().Any(value => value.Equals(name, StringComparison.OrdinalIgnoreCase))) return name;
        // Module URLs are application configuration, never untrusted form values.
        if (!language.Any(char.IsControl) && !language.Contains('\\') &&
            (language.StartsWith('/') && !language.StartsWith("//") || Uri.TryCreate(language, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http")) return language;
        throw new ArgumentException("Choose a supported code language or an HTTP(S)/root-relative ES module URL.", nameof(language));
    }
}
