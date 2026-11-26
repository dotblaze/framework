using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DotBlaze;

/// <summary>
/// Laravel's localization. Translations live in the <c>lang</c> directory:
/// <list type="bullet">
/// <item><c>lang/id.json</c>: strings keyed by their default text, <c>{ "Welcome back!": "Selamat datang kembali!" }</c>.</item>
/// <item><c>lang/id/messages.json</c>: short keys, <c>{ "welcome": "Selamat datang, :name" }</c>, used as <c>"messages.welcome"</c> (nested objects with dots).</item>
/// </list>
/// The current locale is per request (or job, or command): <see cref="SetLocale"/>. It starts as <c>app.locale</c>, and missing
/// strings fall back to <c>app.fallback_locale</c>, then to the key itself.
/// </summary>
public static partial class Lang
{
    static readonly AsyncLocal<string?> current = new();
    static Translator Translator => Facade.Resolve<Translator>();

    /// <summary>The current locale, e.g. "en".</summary>
    public static string Locale => current.Value ?? Translator.DefaultLocale;

    /// <summary>
    /// Change the locale for the rest of this request (or job). It also sets the culture, so dates, numbers, and validation
    /// messages follow it.
    /// </summary>
    public static void SetLocale(string locale)
    {
        current.Value = locale;
        try
        {
            var culture = CultureInfo.GetCultureInfo(locale.Replace('_', '-'));
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
        }
        catch (CultureNotFoundException) { }   // a locale name .NET does not know still selects the translation files
    }

    public static bool IsLocale(string locale) => string.Equals(Locale, locale, StringComparison.OrdinalIgnoreCase);

    /// <summary>The translation of <paramref name="key"/>, with <c>:placeholders</c> replaced: <c>Lang.Get("messages.welcome", new { name = "Ali" })</c>.</summary>
    public static string Get(string key, object? replace = null, string? locale = null) =>
        Replace(Translator.Find(key, locale ?? Locale) ?? key, replace);

    /// <summary>Is there a translation for <paramref name="key"/>?</summary>
    public static bool Has(string key, string? locale = null) => Translator.Find(key, locale ?? Locale, fallback: false) is not null;

    /// <summary>
    /// Pick the plural form for <paramref name="count"/>: <c>"apple|apples"</c>, or explicit ranges
    /// <c>"{0} No apples|{1} One apple|[2,*] :count apples"</c>. <c>:count</c> is replaced too.
    /// </summary>
    public static string Choice(string key, long count, object? replace = null, string? locale = null)
    {
        var line = Translator.Find(key, locale ?? Locale) ?? key;
        var values = replace is null ? new Dictionary<string, object?>() : Support.Naming.ToDictionary(replace);
        values.TryAdd("count", count);
        return Replace(Pick(line, count), values);
    }

    static string Pick(string line, long count)
    {
        var parts = line.Split('|');
        foreach (var part in parts)
        {
            var match = Interval().Match(part);
            if (!match.Success) continue;
            var inner = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
            var text = part[match.Length..].TrimStart();
            if (match.Groups[1].Success && inner.Split(',').Any(v => long.TryParse(v, out var n) && n == count)) return text;
            if (match.Groups[2].Success && inner.Split(',') is [var from, var to]
                && (from.Trim() == "*" || count >= long.Parse(from)) && (to.Trim() == "*" || count <= long.Parse(to))) return text;
        }
        var plain = parts.Where(p => !Interval().IsMatch(p)).ToArray();
        if (plain.Length == 0) return parts[^1];
        return count == 1 || plain.Length == 1 ? plain[0] : plain[1];
    }

    static string Replace(string line, object? replace)
    {
        if (replace is null) return line;
        var values = replace as Dictionary<string, object?> ?? Support.Naming.ToDictionary(replace);
        foreach (var (name, value) in values.OrderByDescending(kv => kv.Key.Length))
        {
            var text = Convert.ToString(value, CultureInfo.CurrentCulture) ?? "";
            line = line.Replace(":" + name.ToUpperInvariant(), text.ToUpperInvariant())
                .Replace(":" + char.ToUpperInvariant(name[0]) + name[1..], text.Length > 0 ? char.ToUpperInvariant(text[0]) + text[1..] : text)
                .Replace(":" + name, text);
        }
        return line;
    }

    [GeneratedRegex(@"^\s*(?:\{([^}]*)\}|\[([^\]]*)\])")]
    private static partial Regex Interval();
}

/// <summary>Loads and caches the translation files. Singleton.</summary>
internal sealed class Translator(IConfiguration config, IHostEnvironment environment)
{
    readonly ConcurrentDictionary<string, Dictionary<string, string>> locales = new(StringComparer.OrdinalIgnoreCase);

    public string DefaultLocale => config["app:locale"] is { Length: > 0 } l ? l : "en";
    string? Fallback => config["app:fallback_locale"] is { Length: > 0 } f ? f : null;
    string Directory => config["app:lang_path"] ?? Path.Combine(environment.ContentRootPath, "lang");

    public string? Find(string key, string locale, bool fallback = true)
    {
        if (Lines(locale).TryGetValue(key, out var line)) return line;
        if (fallback && Fallback is { } other && !string.Equals(other, locale, StringComparison.OrdinalIgnoreCase) && Lines(other).TryGetValue(key, out line)) return line;
        return null;
    }

    Dictionary<string, string> Lines(string locale) => locales.GetOrAdd(locale, Load);

    // lang/{locale}.json (keys as written) and lang/{locale}/{file}.json (keys "file.key", nested objects joined with dots).
    Dictionary<string, string> Load(string locale)
    {
        var lines = new Dictionary<string, string>(StringComparer.Ordinal);
        var root = Directory;
        var json = Path.Combine(root, locale + ".json");
        if (File.Exists(json)) Flatten(Parse(json), "", lines);
        var folder = Path.Combine(root, locale);
        if (System.IO.Directory.Exists(folder))
            foreach (var file in System.IO.Directory.GetFiles(folder, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                var group = Path.GetRelativePath(folder, file)[..^".json".Length].Replace(Path.DirectorySeparatorChar, '/');
                Flatten(Parse(file), group + ".", lines);
            }
        return lines;
    }

    static JsonElement Parse(string file)
    {
        try { return JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }).RootElement; }
        catch (JsonException e) { throw new InvalidOperationException($"Translation file {file} is not valid JSON: {e.Message}", e); }
    }

    static void Flatten(JsonElement element, string prefix, Dictionary<string, string> lines)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.Object) Flatten(property.Value, prefix + property.Name + ".", lines);
            else lines[prefix + property.Name] = property.Value.ToString();
        }
    }
}
