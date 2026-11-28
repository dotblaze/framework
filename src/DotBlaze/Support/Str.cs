using System.Globalization;
using Humanizer;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DotBlaze.Support;

public static partial class Str
{
    const string Alphanumeric = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    public static string Slug(string value, char separator = '-', string? language = "en", IReadOnlyDictionary<string, string>? dictionary = null) =>
        Slug(value, separator.ToString(), language, dictionary);

    public static string Slug(string value, string separator, string? language = "en", IReadOnlyDictionary<string, string>? dictionary = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(separator);
        value = language is null ? value : Ascii(value, language);
        value = value.Replace(separator == "-" ? "_" : "-", separator);
        foreach (var pair in dictionary ?? new Dictionary<string, string> { ["@"] = "at" })
            value = value.Replace(pair.Key, separator + pair.Value + separator, StringComparison.Ordinal);
        var escaped = Regex.Escape(separator).Replace("-", @"\-").Replace("]", @"\]");
        value = Regex.Replace(value.ToLowerInvariant(), $@"[^{escaped}\p{{L}}\p{{N}}\s]+", "", RegexOptions.None, TimeSpan.FromSeconds(1));
        return Regex.Replace(value, $@"[{escaped}\s]+", _ => separator, RegexOptions.None, TimeSpan.FromSeconds(1)).Trim(separator.ToCharArray());
    }

    /// <summary>Limits Unicode display columns, preserving complete surrogate pairs.</summary>
    public static string Limit(string value, int limit = 100, string end = "...", bool preserveWords = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        if (value.EnumerateRunes().Sum(DisplayWidth) <= limit) return value;
        if (preserveWords) value = Regex.Replace(StripTags(value), @"[\r\n]+", " ").Trim();
        var width = 0;
        var offset = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            var next = width + DisplayWidth(rune);
            if (next > limit) break;
            width = next;
            offset += rune.Utf16SequenceLength;
        }
        var trimmed = value[..offset].TrimEnd();
        if (preserveWords && offset < value.Length && !char.IsWhiteSpace(value[offset]))
        {
            var boundary = trimmed.LastIndexOfAny([' ', '\t', '\r', '\n']);
            if (boundary >= 0) trimmed = trimmed[..boundary];
        }
        return trimmed + end;
    }

    // shortcut: common East Asian/emoji widths, use versioned Unicode width data when exact mb_strwidth parity is required.
    static int DisplayWidth(Rune rune) => rune.Value is >= 0x1100 and <= 0x115F or 0x2329 or 0x232A
        or >= 0x2E80 and <= 0xA4CF or >= 0xAC00 and <= 0xD7A3 or >= 0xF900 and <= 0xFAFF
        or >= 0xFE10 and <= 0xFE19 or >= 0xFE30 and <= 0xFE6F or >= 0xFF01 and <= 0xFF60
        or >= 0xFFE0 and <= 0xFFE6 or >= 0x1F300 and <= 0x1FAFF or >= 0x20000 and <= 0x3FFFD ? 2 : 1;

    public static string Snake(string value, string delimiter = "_") => WordSeparators().Replace(Naming.Snake(value), "_").Trim('_').Replace("_", delimiter);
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

    public static string Between(string value, string from, string to) =>
        from.Length == 0 || to.Length == 0 ? value : BeforeLast(After(value, from), to);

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

    public static string Plural(string value, long count = 2, bool prependCount = false) =>
        (prependCount ? count.ToString("N0", CultureInfo.CurrentCulture) + " " : "") +
        (count is 1 or -1 ? value : Inflect(value, word => word.Pluralize(inputIsKnownToBeSingular: false)));
    public static string Singular(string value) => Inflect(value, word => word.Singularize(inputIsKnownToBePlural: false));
    public static string Counted(string value, long count) => Plural(value, count, prependCount: true);
    public static string PluralStudly(string value, long count = 2)
    {
        var last = 0;
        for (var i = 1; i < value.Length; i++) if (char.IsUpper(value[i])) last = i;
        return value[..last] + Plural(value[last..], count);
    }

    static string Inflect(string value, Func<string, string> inflect)
    {
        if (value.Length == 0) return value;
        var lower = value.ToLowerInvariant();
        var result = inflect(lower);
        var common = 0;
        while (common < Math.Min(lower.Length, result.Length) && lower[common] == result[common]) common++;
        var suffix = result[common..];
        var inflected = value[..common] + (value == value.ToUpperInvariant() ? suffix.ToUpperInvariant() : suffix);
        return common == 0 && char.IsUpper(value[0]) ? Ucfirst(inflected) : inflected;
    }

    public static string Random(int length = 16) => RandomNumberGenerator.GetString(Alphanumeric, length);

    public static string Uuid() => Guid.NewGuid().ToString();

    public static string Uuid7(DateTimeOffset? time = null) => Guid.CreateVersion7(time ?? Date.UtcNow).ToString();

    /// <summary>A timestamp-first version 4 COMB UUID, with Laravel's 10-microsecond timestamp prefix.</summary>
    public static string OrderedUuid()
    {
        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes);
        var timestamp = (Date.UtcNow.UtcTicks - DateTimeOffset.UnixEpoch.Ticks) / 100;
        for (var i = 5; i >= 0; i--) { bytes[i] = (byte)timestamp; timestamp >>= 8; }
        bytes[6] = (byte)((bytes[6] & 0x0f) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3f) | 0x80);
        return new Guid(bytes, bigEndian: true).ToString();
    }

    public static bool IsUuid(string? value, int? version = null)
    {
        if (!Guid.TryParseExact(value, "D", out var guid)) return false;
        return version is null || guid.Version == version;
    }

    public static string Password(int length = 32, bool letters = true, bool numbers = true, bool symbols = true, bool spaces = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        var pools = new List<string>();
        if (letters) pools.Add(Alphanumeric[..52]);
        if (numbers) pools.Add("0123456789");
        if (symbols) pools.Add("~!#$%^&*()-_.,<>?/\\{}[]|:;");
        if (spaces) pools.Add(" ");
        if (pools.Count == 0) throw new ArgumentException("At least one character pool must be enabled.");
        var poolOrder = pools.ToArray();
        RandomNumberGenerator.Shuffle(poolOrder.AsSpan());
        var chars = RandomNumberGenerator.GetString(string.Concat(pools), length).ToCharArray();
        for (var i = 0; i < Math.Min(length, pools.Count); i++)
            chars[i] = poolOrder[i][RandomNumberGenerator.GetInt32(poolOrder[i].Length)];
        RandomNumberGenerator.Shuffle(chars.AsSpan());
        return new string(chars);
    }

    /// <summary>
    /// A ULID: 26 characters (Crockford Base32), time-ordered (48-bit milliseconds) and random (80 bits), like Laravel's
    /// <c>Str::ulid()</c>. Ids made in the same millisecond by this process keep increasing.
    /// </summary>
    public static string Ulid() => UlidGenerator.Next(Date.UtcNow);

    public static bool IsUlid(string? value) =>
        value is { Length: 26 } && value[0] <= '7' && value.All(c => UlidGenerator.Alphabet.Contains(char.ToUpperInvariant(c)));

    public static Stringable Of(string value) => new(value);

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex WordSeparators();

    [GeneratedRegex(@"\S+")]
    private static partial Regex WordMatches();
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

