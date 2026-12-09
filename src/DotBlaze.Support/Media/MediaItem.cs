using System.Text.Json;

namespace DotBlaze.Support.Media;

/// <summary>A display-only attachment. Private files need authorized URLs; Path is resolved on a storage disk.</summary>
public sealed record MediaItem
{
    public string? Url { get; init; }
    public string? Path { get; init; }
    public string? Name { get; init; }
    public string? MimeType { get; init; }
    public string? ThumbnailUrl { get; init; }
    public string? Caption { get; init; }
    public long? Size { get; init; }

    public string Kind => MimeType?.Split(';')[0].Trim().ToLowerInvariant() switch
    {
        "image/jpeg" or "image/png" or "image/gif" or "image/webp" or "image/avif" or "image/bmp" => "image",
        "video/mp4" or "video/webm" or "video/ogg" => "video",
        "audio/mpeg" or "audio/mp4" or "audio/ogg" or "audio/wav" or "audio/webm" or "audio/flac" => "audio",
        "application/pdf" => "pdf",
        "text/plain" or "text/csv" or "application/json" => "text",
        _ => "file"
    };

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Url) == string.IsNullOrWhiteSpace(Path))
            throw new ArgumentException("Media items need exactly one Url or Path.");
        if (Url is not null) ValidateUrl(Url);
        if (ThumbnailUrl is not null) ValidateUrl(ThumbnailUrl);
        if (Path is not null && (Path.Length > 2048 || Path.StartsWith('/') || Path.IndexOfAny(['\\', ':', '?', '#', '%']) >= 0
            || Path.Any(char.IsControl) || Path.Split('/').Any(p => p is "" or "." or "..")))
            throw new ArgumentException("Media paths must be relative storage paths without traversal.");
        if (Name?.Length > 512 || Caption?.Length > 4000 || MimeType?.Length > 128 || Size is < 0)
            throw new ArgumentException("Media metadata exceeds its limits.");
    }

    public static void ValidateUrl(string url)
    {
        if (url.Length is 0 or > 8192 || url != url.Trim() || url.Any(char.IsControl) || url.Contains('\\')
            || url.StartsWith("//") || (!url.StartsWith('/') && (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length != 0)))
            throw new ArgumentException("Media URLs must be root-relative or absolute HTTP(S) URLs without credentials.");
    }
}

/// <summary>Shared state: typed items, a JSON array, or JsonElement.</summary>
public static class MediaItems
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public const int MaximumItems = 200;
    public static IReadOnlyList<MediaItem> Read(object? state)
    {
        if (state is null || state is string { Length: 0 }) return [];
        IReadOnlyList<MediaItem> items;
        if (state is IEnumerable<MediaItem> typed) items = typed.Take(MaximumItems + 1).ToArray();
        else
        {
            var json = state switch { string text => text, JsonElement element => element.GetRawText(), _ => JsonSerializer.Serialize(state, Json) };
            if (json.Length > 1_000_000) throw new ArgumentException("Media JSON exceeds 1 MB.");
            try { items = JsonSerializer.Deserialize<MediaItem[]>(json, Json) ?? []; }
            catch (JsonException e) { throw new ArgumentException("Media state must be an array of media items.", e); }
        }
        if (items.Count > MaximumItems) throw new ArgumentException($"A gallery supports at most {MaximumItems} items.");
        foreach (var item in items)
        {
            if (item is null) throw new ArgumentException("Media items cannot be null.");
            item.Validate();
        }
        return items;
    }
}
