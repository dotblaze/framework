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

    public static string Random(int length = 16) => RandomNumberGenerator.GetString(Alphanumeric, length);

    public static string Uuid() => Guid.NewGuid().ToString();

    /// <summary>A version 7 UUID: time-ordered, so new ids sort after old ones (like Laravel's <c>Str::orderedUuid</c>).</summary>
    public static string OrderedUuid() => Guid.CreateVersion7().ToString();

    public static bool IsUuid(string? value) => Guid.TryParseExact(value, "D", out _);

    /// <summary>
    /// A ULID: 26 characters (Crockford Base32), time-ordered (48-bit milliseconds) and random (80 bits), like Laravel's
    /// <c>Str::ulid()</c>. Ids made in the same millisecond by this process keep increasing.
    /// </summary>
    public static string Ulid() => UlidGenerator.Next(DateTimeOffset.UtcNow);

    public static bool IsUlid(string? value) =>
        value is { Length: 26 } && value[0] <= '7' && value.All(c => UlidGenerator.Alphabet.Contains(char.ToUpperInvariant(c)));

    public static Stringable Of(string value) => new(value);

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonAlphanumeric();
}

public readonly record struct Stringable(string Value)
{
    public Stringable Trim() => new(Value.Trim());
    public Stringable Lower() => new(Value.ToLowerInvariant());
    public Stringable Upper() => new(Value.ToUpperInvariant());
    public Stringable Replace(string search, string replace) => new(Value.Replace(search, replace));
    public Stringable Slug(char separator = '-') => new(Str.Slug(Value, separator));
    public Stringable Limit(int limit, string end = "...") => new(Str.Limit(Value, limit, end));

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

