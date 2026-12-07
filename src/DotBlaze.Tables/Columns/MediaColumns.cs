namespace DotBlaze.Tables.Columns;

/// <summary>Shows an icon for the state; boolean() shows a check or a cross.</summary>
public sealed class IconColumn : Column
{
    IconColumn(string name) : base(name) { Alignment = "start"; }
    public static IconColumn Make(string name) => new(name);
    public bool IsBoolean { get; private set; }
    public string TrueIconName { get; private set; } = "heroicon-o-check-circle";
    public string FalseIconName { get; private set; } = "heroicon-o-x-circle";
    public string TrueColorName { get; private set; } = "success";
    public string FalseColorName { get; private set; } = "danger";
    public Func<object?, string?>? IconResolver { get; private set; }
    public Func<object?, string?>? ColorResolver { get; private set; }
    /// <summary>xs, sm, md, lg (default) or xl.</summary>
    public string SizeValue { get; private set; } = "lg";

    public IconColumn Boolean(bool enabled = true) { IsBoolean = enabled; return this; }
    public IconColumn TrueIcon(string icon) { TrueIconName = icon; return this; }
    public IconColumn FalseIcon(string icon) { FalseIconName = icon; return this; }
    public IconColumn TrueColor(string color) { TrueColorName = color; return this; }
    public IconColumn FalseColor(string color) { FalseColorName = color; return this; }
    public IconColumn Icon(string icon) { IconResolver = _ => icon; return this; }
    /// <summary>The icon computed from the state: <c>.Icon(state =&gt; state is "draft" ? "heroicon-o-pencil" : "heroicon-o-check-circle")</c>.</summary>
    public IconColumn Icon(Func<object?, string?> icon) { IconResolver = icon; return this; }
    public IconColumn Color(string color) { ColorResolver = _ => color; return this; }
    public IconColumn Color(Func<object?, string?> color) { ColorResolver = color; return this; }
    public IconColumn Size(string size)
    {
        if (size is not ("xs" or "sm" or "md" or "lg" or "xl" or "2xl")) throw new ArgumentException("Use xs, sm, md, lg, xl or 2xl.", nameof(size));
        SizeValue = size; return this;
    }
    static bool Truthy(object? state) => state switch { null => false, bool b => b, string s => s is "1" or "true" or "on" or "yes", _ => Formatting.TryNumber(state, out var n) ? n != 0 : true };
    /// <summary>The icon and color for the record, or null when nothing is shown.</summary>
    public (string Icon, string? Color)? Resolve(object record)
    {
        var state = State(record);
        if (IsBoolean || IconResolver is null && state is bool)
        {
            var on = Truthy(state);
            return (IconResolver?.Invoke(state) ?? (on ? TrueIconName : FalseIconName), ColorResolver?.Invoke(state) ?? (on ? TrueColorName : FalseColorName));
        }
        var icon = IconResolver?.Invoke(state);
        return string.IsNullOrEmpty(icon) ? null : (icon, ColorResolver?.Invoke(state));
    }
    public override string Format(object? value) => Formatter is not null ? Formatter(value) : IsBoolean || value is bool ? (Truthy(value) ? "Yes" : "No") : base.Format(value);
}

/// <summary>Shows images from URLs or stored paths (on a storage disk); several images can be stacked.</summary>
public sealed class ImageColumn : Column
{
    ImageColumn(string name) : base(name) { }
    public static ImageColumn Make(string name) => new(name);
    public string? DiskName { get; private set; }
    public bool IsCircular { get; private set; }
    public bool IsSquare { get; private set; }
    public int HeightPixels { get; private set; } = 40;
    public int? WidthPixels { get; private set; }
    public bool IsStacked { get; private set; }
    public int OverlapValue { get; private set; } = 2;
    public int RingValue { get; private set; } = 2;
    public int LimitValue { get; private set; }
    public bool ShowsLimitedRemainingText { get; private set; }
    public string? DefaultUrl { get; private set; }
    public string? SeparatorText { get; private set; }

    /// <summary>The storage disk the stored paths are on; their URLs come from Storage.Disk(name).Url(path).</summary>
    public ImageColumn Disk(string disk) { DiskName = disk; return this; }
    public ImageColumn Circular(bool enabled = true) { IsCircular = enabled; return this; }
    public ImageColumn Square(bool enabled = true) { IsSquare = enabled; return this; }
    /// <summary>The image height (and width for square/circular images) in pixels.</summary>
    public ImageColumn ImageSize(int pixels) { ArgumentOutOfRangeException.ThrowIfLessThan(pixels, 8); HeightPixels = pixels; WidthPixels = pixels; return this; }
    public ImageColumn ImageHeight(int pixels) { ArgumentOutOfRangeException.ThrowIfLessThan(pixels, 8); HeightPixels = pixels; return this; }
    public ImageColumn ImageWidth(int pixels) { ArgumentOutOfRangeException.ThrowIfLessThan(pixels, 8); WidthPixels = pixels; return this; }
    /// <summary>Overlaps several images, like an avatar group.</summary>
    public ImageColumn Stacked(bool enabled = true) { IsStacked = enabled; return this; }
    /// <summary>How much stacked images overlap (0 to 8, in quarter rems).</summary>
    public ImageColumn Overlap(int overlap) { OverlapValue = Math.Clamp(overlap, 0, 8); return this; }
    public ImageColumn Ring(int ring) { RingValue = Math.Clamp(ring, 0, 8); return this; }
    public ImageColumn Limit(int images) { ArgumentOutOfRangeException.ThrowIfLessThan(images, 1); LimitValue = images; return this; }
    /// <summary>Shows "+N" after the limited images.</summary>
    public ImageColumn LimitedRemainingText(bool enabled = true) { ShowsLimitedRemainingText = enabled; return this; }
    /// <summary>The image shown when the state is empty.</summary>
    public ImageColumn DefaultImageUrl(string url)
    {
        if (!Formatting.IsSafeUrl(url) && !url.StartsWith("data:image/", StringComparison.Ordinal)) throw new ArgumentException("Use an http(s) or site-relative URL.", nameof(url));
        DefaultUrl = url; return this;
    }
    /// <summary>Splits a string state into several paths.</summary>
    public ImageColumn Separator(string separator = ",") { SeparatorText = separator; return this; }

    /// <summary>The URL of one stored path or URL, or null when it is not a safe URL.</summary>
    public string? ImageUrl(object? item)
    {
        var path = Support.PropertyPath.Format(item);
        if (path.Length == 0) return null;
        if (Formatting.IsSafeUrl(path)) return path;
        if (path.StartsWith("data:image/", StringComparison.Ordinal) && !path.Contains('"')) return path;
        if (path.Contains("..") || path.Contains(':') || path.StartsWith('/')) return null;
        var url = DiskName is null ? Storage.Url(path) : Storage.Disk(DiskName).Url(path);
        return Formatting.IsSafeUrl(url) ? url : null;
    }
    /// <summary>The image URLs for the record (after the limit) and how many more there are.</summary>
    public (IReadOnlyList<string> Urls, int Remaining) Images(object record)
    {
        var urls = Formatting.Items(State(record), SeparatorText).Select(ImageUrl).OfType<string>().ToList();
        if (urls.Count == 0 && DefaultUrl is not null) urls.Add(DefaultUrl);
        if (LimitValue > 0 && urls.Count > LimitValue) return (urls.Take(LimitValue).ToArray(), urls.Count - LimitValue);
        return (urls, 0);
    }
}

/// <summary>Shows a color swatch for a CSS color state (#hex, rgb(), hsl(), oklch()).</summary>
public sealed class ColorColumn : Column
{
    ColorColumn(string name) : base(name) { }
    public static ColorColumn Make(string name) => new(name);
    public bool IsCopyable { get; private set; }
    public string CopyMessage { get; private set; } = "Copied!";
    public ColorColumn Copyable(bool enabled = true, string message = "Copied!") { IsCopyable = enabled; CopyMessage = message; return this; }
    /// <summary>The safe CSS colors of the state (a list state shows several swatches).</summary>
    public IReadOnlyList<string> Colors(object record) =>
        Formatting.Items(State(record)).Select(Support.PropertyPath.Format).Where(Formatting.IsCssColor).Select(c => c.Trim()).ToArray();
}
