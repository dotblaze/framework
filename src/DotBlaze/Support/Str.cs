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
