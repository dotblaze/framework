using DotBlaze.Support.Media;
using DotBlaze.Widgets;

namespace SampleApp.Panel.Widgets;

public sealed class SampleMedia : MediaWidget
{
    public override string? Heading => "Media widget";
    public override string? Description => "Local sample files: images, video, audio, PDF, text, and a download-only file.";
    public static IReadOnlyList<MediaItem> Files => [
        new() { Url = "/media-samples/landscape.png", Name = "Landscape.png", MimeType = "image/png", Caption = "Open, zoom, and drag to pan." },
        new() { Url = "/media-samples/pattern.png", Name = "Pattern.png", MimeType = "image/png" },
        new() { Url = "/media-samples/clip.mp4", Name = "Clip.mp4", MimeType = "video/mp4", ThumbnailUrl = "/media-samples/pattern.png" },
        new() { Url = "/media-samples/tone.wav", Name = "Tone.wav", MimeType = "audio/wav" },
        new() { Url = "/media-samples/guide.pdf", Name = "Guide.pdf", MimeType = "application/pdf" },
        new() { Url = "/media-samples/readme.txt", Name = "Readme.txt", MimeType = "text/plain" },
        new() { Url = "/media-samples/archive.zip", Name = "Archive.zip", MimeType = "application/zip" }
    ];
    public override Task<IReadOnlyList<MediaItem>> GetItems() => Task.FromResult(Files);
}
