namespace DotBlaze.Support.Colors;

/// <summary>An 11-shade color palette (50, 100, 200 … 900, 950), as used by the panel's color system.</summary>
public sealed class Palette
{
    public static readonly int[] Shades = [50, 100, 200, 300, 400, 500, 600, 700, 800, 900, 950];
    readonly string[] values;
    public Palette(IReadOnlyList<string> values) : this(values, validate: true) { }
    internal Palette(IReadOnlyList<string> values, bool validate)
    {
        if (values.Count != Shades.Length) throw new ArgumentException("A palette needs 11 shades (50 to 950).", nameof(values));
        if (validate) foreach (var value in values) Color.EnsureCss(value);
        this.values = values.ToArray();
    }
    /// <summary>The CSS value of a shade such as 500.</summary>
    public string this[int shade] => values[Array.IndexOf(Shades, shade) is var i and >= 0 ? i : throw new ArgumentOutOfRangeException(nameof(shade))];
    public IEnumerable<(int Shade, string Value)> Values => Shades.Zip(values);
}

/// <summary>The Tailwind color palettes, and palettes generated from any CSS color.</summary>
public static class Color
{
    public static Palette Slate { get; } = new(["#f8fafc", "#f1f5f9", "#e2e8f0", "#cbd5e1", "#94a3b8", "#64748b", "#475569", "#334155", "#1e293b", "#0f172a", "#020617"]);
    public static Palette Gray { get; } = new(["#f9fafb", "#f3f4f6", "#e5e7eb", "#d1d5db", "#9ca3af", "#6b7280", "#4b5563", "#374151", "#1f2937", "#111827", "#030712"]);
    public static Palette Zinc { get; } = new(["#fafafa", "#f4f4f5", "#e4e4e7", "#d4d4d8", "#a1a1aa", "#71717a", "#52525b", "#3f3f46", "#27272a", "#18181b", "#09090b"]);
    public static Palette Neutral { get; } = new(["#fafafa", "#f5f5f5", "#e5e5e5", "#d4d4d4", "#a3a3a3", "#737373", "#525252", "#404040", "#262626", "#171717", "#0a0a0a"]);
    public static Palette Stone { get; } = new(["#fafaf9", "#f5f5f4", "#e7e5e4", "#d6d3d1", "#a8a29e", "#78716c", "#57534e", "#44403c", "#292524", "#1c1917", "#0c0a09"]);
    public static Palette Red { get; } = new(["#fef2f2", "#fee2e2", "#fecaca", "#fca5a5", "#f87171", "#ef4444", "#dc2626", "#b91c1c", "#991b1b", "#7f1d1d", "#450a0a"]);
    public static Palette Orange { get; } = new(["#fff7ed", "#ffedd5", "#fed7aa", "#fdba74", "#fb923c", "#f97316", "#ea580c", "#c2410c", "#9a3412", "#7c2d12", "#431407"]);
    public static Palette Amber { get; } = new(["#fffbeb", "#fef3c7", "#fde68a", "#fcd34d", "#fbbf24", "#f59e0b", "#d97706", "#b45309", "#92400e", "#78350f", "#451a03"]);
    public static Palette Yellow { get; } = new(["#fefce8", "#fef9c3", "#fef08a", "#fde047", "#facc15", "#eab308", "#ca8a04", "#a16207", "#854d0e", "#713f12", "#422006"]);
    public static Palette Lime { get; } = new(["#f7fee7", "#ecfccb", "#d9f99d", "#bef264", "#a3e635", "#84cc16", "#65a30d", "#4d7c0f", "#3f6212", "#365314", "#1a2e05"]);
    public static Palette Green { get; } = new(["#f0fdf4", "#dcfce7", "#bbf7d0", "#86efac", "#4ade80", "#22c55e", "#16a34a", "#15803d", "#166534", "#14532d", "#052e16"]);
    public static Palette Emerald { get; } = new(["#ecfdf5", "#d1fae5", "#a7f3d0", "#6ee7b7", "#34d399", "#10b981", "#059669", "#047857", "#065f46", "#064e3b", "#022c22"]);
    public static Palette Teal { get; } = new(["#f0fdfa", "#ccfbf1", "#99f6e4", "#5eead4", "#2dd4bf", "#14b8a6", "#0d9488", "#0f766e", "#115e59", "#134e4a", "#042f2e"]);
    public static Palette Cyan { get; } = new(["#ecfeff", "#cffafe", "#a5f3fc", "#67e8f9", "#22d3ee", "#06b6d4", "#0891b2", "#0e7490", "#155e75", "#164e63", "#083344"]);
    public static Palette Sky { get; } = new(["#f0f9ff", "#e0f2fe", "#bae6fd", "#7dd3fc", "#38bdf8", "#0ea5e9", "#0284c7", "#0369a1", "#075985", "#0c4a6e", "#082f49"]);
    public static Palette Blue { get; } = new(["#eff6ff", "#dbeafe", "#bfdbfe", "#93c5fd", "#60a5fa", "#3b82f6", "#2563eb", "#1d4ed8", "#1e40af", "#1e3a8a", "#172554"]);
    public static Palette Indigo { get; } = new(["#eef2ff", "#e0e7ff", "#c7d2fe", "#a5b4fc", "#818cf8", "#6366f1", "#4f46e5", "#4338ca", "#3730a3", "#312e81", "#1e1b4b"]);
    public static Palette Violet { get; } = new(["#f5f3ff", "#ede9fe", "#ddd6fe", "#c4b5fd", "#a78bfa", "#8b5cf6", "#7c3aed", "#6d28d9", "#5b21b6", "#4c1d95", "#2e1065"]);
    public static Palette Purple { get; } = new(["#faf5ff", "#f3e8ff", "#e9d5ff", "#d8b4fe", "#c084fc", "#a855f7", "#9333ea", "#7e22ce", "#6b21a8", "#581c87", "#3b0764"]);
    public static Palette Fuchsia { get; } = new(["#fdf4ff", "#fae8ff", "#f5d0fe", "#f0abfc", "#e879f9", "#d946ef", "#c026d3", "#a21caf", "#86198f", "#701a75", "#4a044e"]);
    public static Palette Pink { get; } = new(["#fdf2f8", "#fce7f3", "#fbcfe8", "#f9a8d4", "#f472b6", "#ec4899", "#db2777", "#be185d", "#9d174d", "#831843", "#500724"]);
    public static Palette Rose { get; } = new(["#fff1f2", "#ffe4e6", "#fecdd3", "#fda4af", "#fb7185", "#f43f5e", "#e11d48", "#be123c", "#9f1239", "#881337", "#4c0519"]);

    /// <summary>A palette derived from one CSS color (its 500 shade), mixing toward white and black for the other shades.</summary>
    public static Palette From(string color)
    {
        EnsureCss(color);
        string Mix(int percent, string with) => $"color-mix(in oklab, {color} {percent}%, {with})";
        return new([Mix(8, "white"), Mix(16, "white"), Mix(32, "white"), Mix(52, "white"), Mix(76, "white"), color,
            Mix(86, "black"), Mix(70, "black"), Mix(56, "black"), Mix(44, "black"), Mix(28, "black")], validate: false);
    }

    /// <summary>The named Tailwind palette ("amber", "sky"…), or null.</summary>
    public static Palette? Named(string name) => typeof(Color).GetProperty(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.IgnoreCase)?.GetValue(null) as Palette;

    public static void EnsureCss(string value)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(value, @"^(#[0-9a-fA-F]{3,8}|(rgb|rgba|hsl|hsla|oklch|oklab)\([0-9a-zA-Z.,%/# \-]+\)|[a-zA-Z]+)$"))
            throw new ArgumentException("Use a CSS color such as #6366f1, rgb(99 102 241) or oklch(...).", nameof(value));
    }
}
