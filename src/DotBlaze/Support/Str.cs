using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DotBlaze.Support;

public static partial class Str
{
    const string Alphanumeric = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    public static string Slug(string value, char separator = '-')
    {
        var withoutMarks = new StringBuilder();
        foreach (var c in value.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                withoutMarks.Append(char.ToLowerInvariant(c));

        return NonAlphanumeric().Replace(withoutMarks.ToString(), separator.ToString()).Trim(separator);
    }

    public static string Limit(string value, int limit, string end = "...") =>
        value.Length <= limit ? value : value[..limit].TrimEnd() + end;

    public static string Snake(string value) => WordSeparators().Replace(Naming.Snake(value), "_").Trim('_');
    public static string Kebab(string value) => Snake(value).Replace('_', '-');
    public static string Studly(string value) => string.Concat(Snake(value).Split('_', StringSplitOptions.RemoveEmptyEntries)
        .Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
    public static string Camel(string value)
    {
        var studly = Studly(value);
        return studly.Length == 0 ? studly : char.ToLowerInvariant(studly[0]) + studly[1..];
    }
    public static string Headline(string value) => string.Join(' ', Snake(value).Split('_', StringSplitOptions.RemoveEmptyEntries)
        .Select(word => char.ToUpperInvariant(word[0]) + word[1..]));

    public static string Before(string value, string search)
    {
        var index = search.Length == 0 ? -1 : value.IndexOf(search, StringComparison.Ordinal);
        return index < 0 ? value : value[..index];
    }

    public static string After(string value, string search)
    {
        var index = search.Length == 0 ? -1 : value.IndexOf(search, StringComparison.Ordinal);
        return index < 0 ? value : value[(index + search.Length)..];
    }

    public static string Between(string value, string from, string to)
    {
        if (from.Length == 0 || to.Length == 0) return value;
        var start = value.IndexOf(from, StringComparison.Ordinal);
        if (start < 0) return value;
        start += from.Length;
        var end = value.IndexOf(to, start, StringComparison.Ordinal);
        return end < 0 ? value : value[start..end];
    }

    public static string Words(string value, int words = 100, string end = "...")
    {
        ArgumentOutOfRangeException.ThrowIfNegative(words);
        var matches = WordMatches().Matches(value);
        if (matches.Count <= words) return value;
        return (words == 0 ? "" : value[..(matches[words - 1].Index + matches[words - 1].Length)]) + end;
    }

    /// <summary>Mask text elements (including emoji); a negative index counts from the end.</summary>
    public static string Mask(string value, string character, int index, int? length = null)
    {
        if (length is < 0) throw new ArgumentOutOfRangeException(nameof(length));
        var elements = StringInfo.ParseCombiningCharacters(value);
        var start = (int)Math.Clamp(index < 0 ? (long)elements.Length + index : index, 0, elements.Length);
        var count = Math.Min(length ?? elements.Length, elements.Length - start);
        if (count == 0 || character.Length == 0) return value;
        var begin = elements[start];
        var end = start + count == elements.Length ? value.Length : elements[start + count];
        return value[..begin] + string.Concat(Enumerable.Repeat(character, count)) + value[end..];
    }

    public static string Plural(string value, long count = 2) => count == 1 ? value : Inflect(value, Naming.Plural);
    public static string Singular(string value) => Inflect(value, Naming.Singular);

    static string Inflect(string value, Func<string, string> inflect)
    {
        if (value.Length == 0) return value;
        var lower = value.ToLowerInvariant();
        var result = inflect(lower);
        var common = 0;
        while (common < Math.Min(lower.Length, result.Length) && lower[common] == result[common]) common++;
        var suffix = result[common..];
        return value[..common] + (value == value.ToUpperInvariant() ? suffix.ToUpperInvariant() : suffix);
    }

    public static string Random(int length = 16) => RandomNumberGenerator.GetString(Alphanumeric, length);

    public static string Uuid() => Guid.NewGuid().ToString();

    /// <summary>A version 7 UUID: time-ordered, so new ids sort after old ones (like Laravel's <c>Str::orderedUuid</c>).</summary>
    public static string OrderedUuid() => Guid.CreateVersion7().ToString();

    public static bool IsUuid(string? value) => Guid.TryParseExact(value, "D", out _);

    /// <summary>
    /// A ULID: 26 characters (Crockford Base32), time-ordered (48-bit milliseconds) and random (80 bits), like Laravel's
    /// <c>Str::ulid()</c>. Ids made in the same millisecond by this process keep increasing.
    /// </summary>
    public static string Ulid() => UlidGenerator.Next(Date.UtcNow);

    public static bool IsUlid(string? value) =>
        value is { Length: 26 } && value[0] <= '7' && value.All(c => UlidGenerator.Alphabet.Contains(char.ToUpperInvariant(c)));

    public static Stringable Of(string value) => new(value);

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonAlphanumeric();

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex WordSeparators();

    [GeneratedRegex(@"\S+")]
    private static partial Regex WordMatches();
}

public readonly record struct Stringable(string Value)
{
    public Stringable Trim() => new(Value.Trim());
    public Stringable Lower() => new(Value.ToLowerInvariant());
    public Stringable Upper() => new(Value.ToUpperInvariant());
    public Stringable Replace(string search, string replace) => new(Value.Replace(search, replace));
    public Stringable Slug(char separator = '-') => new(Str.Slug(Value, separator));
    public Stringable Limit(int limit, string end = "...") => new(Str.Limit(Value, limit, end));
    public Stringable Snake() => new(Str.Snake(Value));
    public Stringable Camel() => new(Str.Camel(Value));
    public Stringable Studly() => new(Str.Studly(Value));
    public Stringable Kebab() => new(Str.Kebab(Value));
    public Stringable Headline() => new(Str.Headline(Value));
    public Stringable Before(string search) => new(Str.Before(Value, search));
    public Stringable After(string search) => new(Str.After(Value, search));
    public Stringable Between(string from, string to) => new(Str.Between(Value, from, to));
    public Stringable Words(int words = 100, string end = "...") => new(Str.Words(Value, words, end));
    public Stringable Mask(string character, int index, int? length = null) => new(Str.Mask(Value, character, index, length));
    public Stringable Plural(long count = 2) => new(Str.Plural(Value, count));
    public Stringable Singular() => new(Str.Singular(Value));

    public override string ToString() => Value;
    public static implicit operator string(Stringable s) => s.Value;
}

internal static class UlidGenerator
{
    public const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    static readonly object gate = new();
    static long lastTime = -1;
    static readonly byte[] lastRandom = new byte[10];

    public static string Next(DateTimeOffset now)
    {
        var time = now.ToUnixTimeMilliseconds();
        var random = new byte[10];
        lock (gate)
        {
            if (time == lastTime)
            {
                // Monotonic within a millisecond: the random part + 1.
                for (var i = 9; i >= 0 && ++lastRandom[i] == 0; i--) { }
            }
            else
            {
                System.Security.Cryptography.RandomNumberGenerator.Fill(lastRandom);
                lastTime = time;
            }
            lastRandom.CopyTo(random, 0);
        }

        var chars = new char[26];
        for (var i = 9; i >= 0; i--) { chars[i] = Alphabet[(int)(time & 31)]; time >>= 5; }
        // 80 random bits as 16 characters.
        var bits = new System.Numerics.BigInteger([.. random.Reverse(), 0]);
        for (var i = 25; i >= 10; i--) { chars[i] = Alphabet[(int)(bits & 31)]; bits >>= 5; }
        return new string(chars);
    }
}

