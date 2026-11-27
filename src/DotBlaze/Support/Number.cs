using System.Globalization;

namespace DotBlaze.Support;

public static class Number
{
    /// <summary>Currency symbol, decimal places and separators come from the locale.</summary>
    public static string Currency(decimal value, string? locale = null) => value.ToString("C", Culture(locale));

    /// <summary>Percentage points: 12.5 formats as 12.5%, not 1,250%.</summary>
    public static string Percentage(decimal value, int precision = 0, string? locale = null)
    {
        ValidatePrecision(precision);
        return (value / 100).ToString($"P{precision}", Culture(locale));
    }

    public static string FileSize(long bytes, int precision = 2)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        return Scale(bytes, 1024, ["B", "KB", "MB", "GB", "TB", "PB", "EB"], precision, CultureInfo.InvariantCulture, " ");
    }

    public static string Abbreviate(decimal value, int precision = 1, string? locale = null) =>
        Scale(value, 1000, ["", "K", "M", "B", "T"], precision, Culture(locale), "");

    static string Scale(decimal value, int step, string[] units, int precision, CultureInfo culture, string separator)
    {
        ValidatePrecision(precision);
        var unit = 0;
        while (Math.Abs(value) >= step && unit < units.Length - 1) { value /= step; unit++; }
        value = Math.Round(value, precision, MidpointRounding.AwayFromZero);
        if (Math.Abs(value) >= step && unit < units.Length - 1) { value /= step; unit++; }
        var format = precision == 0 ? "0" : "0." + new string('#', precision);
        return value.ToString(format, culture) + separator + units[unit];
    }

    static CultureInfo Culture(string? locale) => locale is null ? CultureInfo.CurrentCulture : CultureInfo.GetCultureInfo(locale.Replace('_', '-'));
    static void ValidatePrecision(int precision)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(precision);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(precision, 28);
    }
}
