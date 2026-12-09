# Media widgets

`MediaWidget` displays a read-only mixed-file gallery on a dashboard or custom page. It shares its renderer and lightbox with [MediaEntry](panel-infolists.md#media-entry), and also works in the [standalone widget host](components-widgets.md).

```csharp
using DotBlaze.Support.Media;
using DotBlaze.Widgets;

public sealed class ProjectFiles : MediaWidget
{
    public override string? Heading => "Project files";
    public override string? DiskName => "public";

    public override Task<IReadOnlyList<MediaItem>> GetItems() =>
        Task.FromResult<IReadOnlyList<MediaItem>>([
            new() {
                Path = "projects/photo.png", Name = "Photo.png",
                MimeType = "image/png", Caption = "Front view", Size = 2048
            },
            new() {
                Url = "/documents/42/download", Name = "Guide.pdf",
                MimeType = "application/pdf"
            }
        ]);
}
```

Register with `panel.Widgets(typeof(ProjectFiles))`, or include its type in a custom page's `GetHeaderWidgets()` / `GetFooterWidgets()`. The default column span is `full`. Standard `Heading`, `Description`, `CanView()`, responsive spans, `IsLazy`, and `PollingInterval` apply. Override `GetItems()` rather than `Load()`: the base loader validates the returned items. Queries must be scoped to authorized records.

No media database model, upload service or additional npm dependency is required. The viewer uses a native modal dialog and native image/audio/video/PDF browser capabilities. Assets are included in the existing Panel and standalone bundles. File contents are only loaded for preview when opened; gallery thumbnails are lazy-loaded.

## Viewer support and limits

- **Images:** JPEG, PNG, GIF, WebP, AVIF and BMP. Zoom/reset and pointer-drag panning. A custom `ThumbnailUrl` can avoid loading large originals in the grid.
- **Video:** MP4, WebM and Ogg; native controls, no autoplay. Actual codec support depends on the browser.
- **Audio:** MP3, MP4 audio, Ogg, WAV, WebM and FLAC; native controls subject to browser codec support.
- **PDF:** fetches at most 20 MiB, requires `application/pdf` and a PDF signature, then embeds an explicitly PDF-typed blob in the browser's native viewer. The frame is not sandboxed because that blocks native PDF plugins; arbitrary URLs and HTML responses are never embedded. Browser PDF support and CSP determine whether it renders. Open/download links remain available if the browser cannot display it.
- **Text:** `text/plain`, `text/csv`, and `application/json`, fetched up to 256 KiB and displayed as UTF-8 text, never HTML. Both response headers and streamed bytes enforce the limit; the response content type must also be supported.
- **Other files:** download/open fallback. No Office conversion, archives preview, HTML execution, or SVG document embedding. MIME types come from application metadata; file extensions do not enable previews.

PDF/text endpoints must serve the correct `Content-Type`. Cross-origin PDF/text fetches require CORS; only same-origin requests carry credentials. No documents are sent to a third-party viewer. For CSP deployments, allow the relevant image/media sources, `connect-src` for PDF/text fetches, and `frame-src blob:` for PDF previews.

The toolbar offers previous/next, item count, open, download and close. Left/right arrows navigate (outside native player controls and image zoom mode), Escape closes, focus is trapped by the native modal and restored to the initiating card. Closing, switching items, or removal during a Live update stops playback and aborts pending preview requests. A Live rerender that replaces the gallery closes its open viewer rather than retaining stale file URLs. The gallery and controls follow the active Panel theme and dark mode; narrow screens use a full-height viewer.

`Download` is a normal browser download link. Cross-origin servers can override download behavior; use your own authorized endpoint with `Content-Disposition: attachment` when a guaranteed download is required. Uploaded active content should be served as an attachment or from a separate untrusted-content origin with appropriate content headers. URL validation does not make arbitrary files trustworthy.

## Data and authorization

Each `MediaItem` requires exactly one `Url` or `Path`. Optional fields are `Name`, `MimeType`, `ThumbnailUrl`, `Caption`, and `Size` in bytes. Paths are relative storage keys, without traversal. URLs must be root-relative or HTTP(S), without embedded credentials, control characters or protocol-relative syntax. A gallery accepts at most 200 items; JSON input is capped at 1 MB. Invalid state throws rather than silently hiding attachments.

For private files, return authorized endpoints or temporary URLs in `Url`. `Path` uses the selected disk's ordinary `Url()` and is not a private-file authorization mechanism. Protect the underlying read/download endpoint on every request. Hiding the widget or its controls does not revoke a file URL that has already been issued.

## Sample and verification

SampleApp's **Showcase → Media Gallery** (`/admin/media-gallery`) displays a widget and infolist with generated local sample files. The `/components` page includes both standalone variants. No external sample media services are used.

```sh
dotnet test tests/SampleApp.Tests/SampleApp.Tests.csproj --filter "FullyQualifiedName~MediaTest|FullyQualifiedName~Standalone|FullyQualifiedName~PanelShellTest"
```

With SampleApp running on `http://localhost:5080`, set `SERVER_LOG` to its development log and run `node tests/Browser/panel.media.e2e.js`. The test registers its own account; do not run against production. It exercises image zoom/pan, focus/keyboard behavior, real audio/video playback, PDF/text, fallback downloads, invalid/oversized responses, teardown, mobile width, and the four Panel themes in light/dark mode.

This feature does not upload, delete, sort or organize files. Those operations remain with your existing application forms and storage authorization.
