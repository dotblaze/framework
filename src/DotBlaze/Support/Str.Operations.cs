using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DotBlaze.Support;

public static partial class Str
{
    static readonly TimeSpan TextRegexTimeout = TimeSpan.FromSeconds(2);
    const string InvisibleText = "\0­͏؜ᅟᅠ឴឵᠎​‌‍‎‏⁠⁡⁢⁣⁤⁥⁪⁫⁬⁭⁮⁯⠀ㅤ﻿ﾠ\U0001D159\U0001D173\U0001D174\U0001D175\U0001D176\U0001D177\U0001D178\U0001D179\U0001D17A\U000E0020";

    static Regex TextRegex(string pattern, RegexOptions options = RegexOptions.None) =>
        new(pattern, options | RegexOptions.CultureInvariant, TextRegexTimeout);

    public static string AfterLast(string value, string search)
    {
        var index = search.Length == 0 ? -1 : value.LastIndexOf(search, StringComparison.Ordinal);
        return index < 0 ? value : value[(index + search.Length)..];
    }

    public static string BeforeLast(string value, string search)
    {
        var index = search.Length == 0 ? -1 : value.LastIndexOf(search, StringComparison.Ordinal);
        return index < 0 ? value : value[..index];
    }

    public static string BetweenFirst(string value, string from, string to) =>
        from.Length == 0 || to.Length == 0 ? value : Before(After(value, from), to);

    public static string? CharAt(string value, int index)
    {
        var length = Length(value);
        return index < -(long)length || index >= length ? null : Substr(value, index, 1);
    }

    public static string ChopStart(string value, string needle) => ReplaceStart(value, needle, "");
    public static string ChopStart(string value, IEnumerable<string> needles)
    {
        foreach (var needle in needles)
            if (StartsWith(value, needle)) return value[needle.Length..];
        return value;
    }
    public static string ChopEnd(string value, string needle) => ReplaceEnd(value, needle, "");
    public static string ChopEnd(string value, IEnumerable<string> needles)
    {
        foreach (var needle in needles)
            if (EndsWith(value, needle)) return value[..^needle.Length];
        return value;
    }

    public static bool Contains(string value, string needle, bool ignoreCase = false) =>
        needle.Length != 0 && value.Contains(needle, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    public static bool Contains(string value, IEnumerable<string> needles, bool ignoreCase = false) =>
        needles.Any(needle => Contains(value, needle, ignoreCase));
    public static bool ContainsAll(string value, string needle, bool ignoreCase = false) => Contains(value, needle, ignoreCase);
    public static bool ContainsAll(string value, IEnumerable<string> needles, bool ignoreCase = false)
    {
        var any = false;
        foreach (var needle in needles)
        {
            any = true;
            if (!Contains(value, needle, ignoreCase)) return false;
        }
        return any;
    }
    public static bool DoesntContain(string value, string needle, bool ignoreCase = false) => !Contains(value, needle, ignoreCase);
    public static bool DoesntContain(string value, IEnumerable<string> needles, bool ignoreCase = false) => !Contains(value, needles, ignoreCase);
    public static bool StartsWith(string value, string needle) => needle.Length != 0 && value.StartsWith(needle, StringComparison.Ordinal);
    public static bool StartsWith(string value, IEnumerable<string> needles) => needles.Any(needle => StartsWith(value, needle));
    public static bool EndsWith(string value, string needle) => needle.Length != 0 && value.EndsWith(needle, StringComparison.Ordinal);
    public static bool EndsWith(string value, IEnumerable<string> needles) => needles.Any(needle => EndsWith(value, needle));
    public static bool DoesntStartWith(string value, string needle) => !StartsWith(value, needle);
    public static bool DoesntStartWith(string value, IEnumerable<string> needles) => !StartsWith(value, needles);
    public static bool DoesntEndWith(string value, string needle) => !EndsWith(value, needle);
    public static bool DoesntEndWith(string value, IEnumerable<string> needles) => !EndsWith(value, needles);

    public static bool Is(string pattern, string value, bool ignoreCase = false) =>
        TextRegex("\\A" + Regex.Escape(pattern).Replace("\\*", ".*") + "\\z",
            RegexOptions.Singleline | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None)).IsMatch(value);
    public static bool Is(IEnumerable<string> patterns, string value, bool ignoreCase = false) =>
        patterns.Any(pattern => Is(pattern, value, ignoreCase));
    public static bool IsAscii(string value) => value.All(char.IsAscii);
    public static bool IsJson(string value)
    {
        try { using var document = JsonDocument.Parse(value, new JsonDocumentOptions { MaxDepth = 512 }); return true; }
        catch (JsonException) { return false; }
    }
    /// <summary>Validate an absolute, well-formed URL with an authority, optionally restricting its schemes.</summary>
    // shortcut: .NET URI validation accepts custom schemes; pass protocols when a scheme allowlist is required.
    public static bool IsUrl(string value, IEnumerable<string>? protocols = null)
    {
        if (!value.Contains("://", StringComparison.Ordinal) || value.Any(char.IsWhiteSpace) ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) || !uri.IsWellFormedOriginalString() || uri.Host.Length == 0)
            return false;
        var allowed = protocols?.ToArray();
        return allowed is null || allowed.Length == 0 || allowed.Contains(uri.Scheme, StringComparer.OrdinalIgnoreCase);
    }

    public static int Length(string value) => value.EnumerateRunes().Count();
    public static string Lower(string value) => value.ToLowerInvariant();
    public static string Upper(string value) => value.ToUpperInvariant();
    public static string Trim(string value, string? characters = null) => TrimText(value, characters, true, true);
    public static string Ltrim(string value, string? characters = null) => TrimText(value, characters, true, false);
    public static string Rtrim(string value, string? characters = null) => TrimText(value, characters, false, true);
    static string TrimText(string value, string? characters, bool left, bool right)
    {
        var runes = value.EnumerateRunes().ToArray();
        var trimmed = (characters ?? InvisibleText).EnumerateRunes().ToHashSet();
        bool IsTrimmed(Rune rune) => trimmed.Contains(rune) || (characters is null && Rune.IsWhiteSpace(rune));
        var start = 0;
        var end = runes.Length;
        if (left) while (start < end && IsTrimmed(runes[start])) start++;
        if (right) while (end > start && IsTrimmed(runes[end - 1])) end--;
        return RuneText(runes, start, end - start);
    }

    public static string Lcfirst(string value) => Lower(Substr(value, 0, 1)) + Substr(value, 1);
    public static string Ucfirst(string value) => Upper(Substr(value, 0, 1)) + Substr(value, 1);
    public static string Ucwords(string value, string separators = " \t\r\n\f\v")
    {
        var boundaries = separators.EnumerateRunes().ToHashSet();
        var result = new StringBuilder(value.Length);
        var capitalize = true;
        foreach (var rune in value.EnumerateRunes())
        {
            result.Append((capitalize ? Rune.ToUpperInvariant(rune) : rune).ToString());
            capitalize = boundaries.Contains(rune);
        }
        return result.ToString();
    }
    public static string Title(string value) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Lower(value));
    public static string Apa(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return value;
        var minor = new HashSet<string>("and as but for if nor or so yet a an the at by in of off on per to up via et ou un une la le les de du des par à".Split(' '));
        var words = TextRegex(@"\S+").Matches(value).Select(match => Lower(match.Value)).ToArray();
        for (var i = 0; i < words.Length; i++)
        {
            var word = words[i];
            if (word.Contains('-'))
                words[i] = string.Join('-', word.Split('-').Select(part => minor.Contains(part) ? part : Ucfirst(part)));
            else if (i == 0 || !minor.Contains(word) || ".!?:—,".Contains(words[i - 1][^1]))
                words[i] = Ucfirst(word);
        }
        return string.Join(' ', words);
    }
    public static string Initials(string value, bool capitalize = false)
    {
        var initials = string.Concat(TextRegex(@"\S+").Matches(value).Select(match => Substr(match.Value, 0, 1)));
        return capitalize ? Upper(initials) : initials;
    }

    public static int? Position(string value, string needle, int offset = 0)
    {
        var length = Length(value);
        var start = offset < 0 ? (long)length + offset : offset;
        if (start < 0 || start > length) throw new ArgumentOutOfRangeException(nameof(offset));
        var utf16Start = Substr(value, 0, (int)start).Length;
        var index = value.IndexOf(needle, utf16Start, StringComparison.Ordinal);
        return index < 0 ? null : Length(value[..index]);
    }
    public static string Substr(string value, int start, int? length = null)
    {
        var runes = value.EnumerateRunes().ToArray();
        var begin = (int)Math.Clamp(start < 0 ? (long)runes.Length + start : start, 0, runes.Length);
        var end = length is null ? runes.Length : length < 0
            ? Math.Max(begin, runes.Length + (long)length.Value)
            : Math.Min(runes.Length, begin + (long)length.Value);
        return RuneText(runes, begin, (int)end - begin);
    }
    static string RuneText(Rune[] runes, int start, int length)
    {
        var result = new StringBuilder(length);
        for (var i = start; i < start + length; i++) result.Append(runes[i].ToString());
        return result.ToString();
    }
    public static int SubstrCount(string value, string needle, int offset = 0, int? length = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(needle);
        value = Substr(value, offset, length);
        var count = 0;
        for (var index = 0; (index = value.IndexOf(needle, index, StringComparison.Ordinal)) >= 0; index += needle.Length) count++;
        return count;
    }
    public static string SubstrReplace(string value, string replace, int offset = 0, int? length = null)
    {
        var count = Length(value);
        var start = (int)Math.Clamp(offset < 0 ? (long)count + offset : offset, 0, count);
        var end = length is null ? count : length < 0
            ? Math.Max(start, count + (long)length.Value)
            : Math.Min(count, start + (long)length.Value);
        return Substr(value, 0, start) + replace + Substr(value, (int)end);
    }
    public static string Take(string value, int limit) => limit < 0 ? Substr(value, limit) : Substr(value, 0, limit);
    public static string Reverse(string value) => string.Concat(value.EnumerateRunes().Reverse().Select(rune => rune.ToString()));

    public static string Remove(string value, string search, bool caseSensitive = true) => Replace(value, search, "", caseSensitive);
    public static string Remove(string value, IEnumerable<string> search, bool caseSensitive = true) => Replace(value, search, "", caseSensitive);
    public static string Repeat(string value, int times)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(times);
        return string.Concat(Enumerable.Repeat(value, times));
    }
    public static string Replace(string value, string search, string replace, bool caseSensitive = true) => search.Length == 0 ? value :
        value.Replace(search, replace, caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
    public static string Replace(string value, IEnumerable<string> search, string replace, bool caseSensitive = true)
    {
        foreach (var needle in search) value = Replace(value, needle, replace, caseSensitive);
        return value;
    }
    public static string Replace(string value, IEnumerable<string> search, IEnumerable<string> replace, bool caseSensitive = true)
    {
        using var replacements = replace.GetEnumerator();
        foreach (var needle in search) value = Replace(value, needle, replacements.MoveNext() ? replacements.Current : "", caseSensitive);
        return value;
    }
    public static string ReplaceArray(string value, string search, IEnumerable<string> replace)
    {
        ArgumentException.ThrowIfNullOrEmpty(search);
        var parts = value.Split(search, StringSplitOptions.None);
        using var replacements = replace.GetEnumerator();
        var result = new StringBuilder(parts[0]);
        for (var i = 1; i < parts.Length; i++) result.Append(replacements.MoveNext() ? replacements.Current : search).Append(parts[i]);
        return result.ToString();
    }
    public static string ReplaceFirst(string value, string search, string replace)
    {
        var index = search.Length == 0 ? -1 : value.IndexOf(search, StringComparison.Ordinal);
        return index < 0 ? value : value[..index] + replace + value[(index + search.Length)..];
    }
    public static string ReplaceLast(string value, string search, string replace)
    {
        var index = search.Length == 0 ? -1 : value.LastIndexOf(search, StringComparison.Ordinal);
        return index < 0 ? value : value[..index] + replace + value[(index + search.Length)..];
    }
    public static string ReplaceStart(string value, string search, string replace) => StartsWith(value, search) ? replace + value[search.Length..] : value;
    public static string ReplaceEnd(string value, string search, string replace) => EndsWith(value, search) ? value[..^search.Length] + replace : value;
    /// <summary>Replace using a .NET regular expression and .NET replacement syntax.</summary>
    public static string ReplaceMatches(string value, string pattern, string replace) => TextRegex(pattern).Replace(value, replace);
    public static string ReplaceMatches(string value, string pattern, Func<Match, string> replace) => TextRegex(pattern).Replace(value, match => replace(match));
    public static string Match(string pattern, string value)
    {
        var match = TextRegex(pattern).Match(value);
        return match.Success ? match.Groups.Count > 1 ? match.Groups[1].Value : match.Value : "";
    }
    public static Collection<string> MatchAll(string pattern, string value) =>
        new(TextRegex(pattern).Matches(value).Select(match => match.Groups.Count > 1 ? match.Groups[1].Value : match.Value));
    public static bool IsMatch(string pattern, string value) => TextRegex(pattern).IsMatch(value);
    public static bool IsMatch(IEnumerable<string> patterns, string value) => patterns.Any(pattern => IsMatch(pattern, value));

    public static string PadBoth(string value, int length, string pad = " ") => PadText(value, length, pad, true, true);
    public static string PadLeft(string value, int length, string pad = " ") => PadText(value, length, pad, true, false);
    public static string PadRight(string value, int length, string pad = " ") => PadText(value, length, pad, false, true);
    static string PadText(string value, int length, string pad, bool left, bool right)
    {
        ArgumentException.ThrowIfNullOrEmpty(pad);
        var missing = (long)length - Length(value);
        if (missing <= 0) return value;
        var before = left ? (int)(right ? missing / 2 : missing) : 0;
        var after = right ? (int)missing - before : 0;
        string Padding(int count) => Substr(Repeat(pad, (int)(((long)count + Length(pad) - 1) / Length(pad))), 0, count);
        return Padding(before) + value + Padding(after);
    }
    public static string Start(string value, string prefix)
    {
        if (prefix.Length == 0) return value;
        var index = 0;
        while (value.AsSpan(index).StartsWith(prefix, StringComparison.Ordinal)) index += prefix.Length;
        return prefix + value[index..];
    }
    public static string Finish(string value, string cap)
    {
        if (cap.Length == 0) return value;
        var end = value.Length;
        while (value.AsSpan(0, end).EndsWith(cap, StringComparison.Ordinal)) end -= cap.Length;
        return value[..end] + cap;
    }
    public static string Wrap(string value, string before, string? after = null) => before + value + (after ?? before);
    public static string Unwrap(string value, string before, string? after = null) => ChopEnd(ChopStart(value, before), after ?? before);
    public static string Squish(string value) => TextRegex(@"[\sㅤᅠ]+").Replace(Trim(value), " ");
    public static string Deduplicate(string value, string characters = " ") => characters.Length == 0 ? value :
        TextRegex("(?:" + Regex.Escape(characters) + "){2,}").Replace(value, _ => characters);
    public static string Deduplicate(string value, IEnumerable<string> characters)
    {
        foreach (var character in characters) value = Deduplicate(value, character);
        return value;
    }
    public static string Swap(string value, IReadOnlyDictionary<string, string> replacements)
    {
        var keys = replacements.Keys.Where(key => key.Length != 0).OrderByDescending(key => key.Length).ToArray();
        return keys.Length == 0 ? value : TextRegex(string.Join('|', keys.Select(Regex.Escape))).Replace(value, match => replacements[match.Value]);
    }
    public static string? Excerpt(string value, string phrase = "", int radius = 100, string omission = "...")
    {
        ArgumentOutOfRangeException.ThrowIfNegative(radius);
        var index = value.IndexOf(phrase, StringComparison.OrdinalIgnoreCase);
        if (index < 0) return null;
        var before = Ltrim(value[..index]);
        var after = Rtrim(value[(index + phrase.Length)..]);
        var start = Ltrim(Substr(before, Math.Max(Length(before) - radius, 0), radius));
        var end = Rtrim(Substr(after, 0, radius));
        return (start == before ? "" : omission) + start + value.Substring(index, phrase.Length) + end + (end == after ? "" : omission);
    }
    public static int WordCount(string value, string? characters = null)
    {
        var letters = @"\p{L}" + Regex.Escape(characters ?? "").Replace("-", @"\-").Replace("]", @"\]");
        return TextRegex("[" + letters + "]+(?:['-][" + letters + "]+)*").Matches(value).Count;
    }
    public static string WordWrap(string value, int characters = 75, string @break = "\n", bool cutLongWords = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(characters);
        ArgumentException.ThrowIfNullOrEmpty(@break);
        return string.Join(@break, value.Split(@break, StringSplitOptions.None).SelectMany(segment => WrapLine(segment)));

        IEnumerable<string> WrapLine(string segment)
        {
            var runes = segment.EnumerateRunes().ToArray();
            var start = 0;
            var lastSpace = -1;
            for (var i = 0; i < runes.Length; i++)
            {
                if (runes[i].Value == ' ') lastSpace = i;
                if (i - start < characters) continue;
                if (lastSpace >= start)
                {
                    yield return RuneText(runes, start, lastSpace - start);
                    start = lastSpace + 1;
                    lastSpace = -1;
                    i = start - 1;
                }
                else if (cutLongWords)
                {
                    yield return RuneText(runes, start, i - start);
                    start = i;
                }
            }
            yield return RuneText(runes, start, runes.Length - start);
        }
    }
}
