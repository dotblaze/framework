# File upload

Panel and standalone forms use bundled **FilePond** and **Cropper.js** (no CDN). Single uploads persist a storage path; multiple uploads persist a JSON array or a converted list. Existing paths are checked against the original record/state before saving. New files are removed if persistence fails. Removing an existing file from a field does not delete it from storage.

```csharp
FileUpload.Make("Cover")
    .Image()
    .ImageEditor()
    .ImageEditorAspectRatioOptions(null, "16:9", "4:3", "1:1")
    .Disk("public").Directory("covers")
    .MaxSize(2048)
    .Openable().Downloadable();

FileUpload.Make("Attachments")
    .Multiple().MinFiles(2).MaxFiles(5)
    .Reorderable().AppendFiles().MaxParallelUploads(2)
    .AcceptedFileTypes("application/pdf", "image/png")
    .MinSize(1).MaxSize(4096)
    .PanelLayout("grid");
```

## Image editor

`ImageEditor()` provides crop, rotate, horizontal/vertical flip, zoom, reset, cancel and apply. Applying uploads the edited image before removing the original selection; cancellation keeps the original. PNG, JPEG and WebP output is supported; editing a GIF produces a static PNG.

- `ImageEditorAspectRatioOptions(null, "16:9", "1:1")`: free crop and fixed ratios.
- `ImageEditorMode(1)`: Cropper view mode, 1–3.
- `ImageEditorEmptyFillColor("#ffffff")`: fill exposed canvas areas.
- `ImageEditorViewportWidth("800")` / `ImageEditorViewportHeight("600")`: output pixel dimensions, up to 16384.
- `Avatar().ImageEditor().CircleCropper()`: circular uploader and transparent circular PNG crop.
- `OrientImagesFromExif(false)`: disable automatic orientation.

Automatic processing without opening the editor:

```csharp
FileUpload.Make("Banner").Image()
    .ImageCropAspectRatio("16:9")
    .AutomaticallyResizeImagesMode("cover") // force, cover, contain
    .AutomaticallyResizeImagesToWidth("1920")
    .AutomaticallyResizeImagesToHeight("1080");
```

These browser transforms are not server-side dimension/aspect-ratio validation.

## Appearance and interactions

- `ImagePreviewHeight("250")`: pixels; existing CSS lengths such as `"8rem"` remain supported.
- `PanelLayout("grid")`, `PanelLayout("integrated")`, `PanelLayout("compact")`.
- `PanelAspectRatio("2:1")`.
- `LoadingIndicatorPosition("left")`, `RemoveUploadedFileButtonPosition("right")`, `UploadButtonPosition("left")`, `UploadProgressIndicatorPosition("left")`.
- `Previewable(false)`, `Pasteable(false)`, `Deletable(false)`.
- `UploadingMessage("Uploading attachment...")`, `LoadingPlaceholder("Loading...")` (plain accessible text).
- `GetOpenableFileUrlUsing(path => ...)`, `GetDownloadableFileUrlUsing(path => ...)`: trusted server callbacks for public/signed URLs. Only HTTP(S) or root-relative URLs are rendered.
- `MimeTypeMap(new Dictionary<string, string> { ["skp"] = "application/vnd.sketchup.skp" })`: browser MIME detection overrides. Server accepted-type validation still applies independently.

FilePond supports progress, cancellation and retry. Live forms upload through the existing signed-snapshot/CSRF-protected endpoint. File count and byte-size constraints are also enforced on the server; size arguments use KB. Live's global temporary-upload limit remains applicable. Server configuration must prevent execution of uploaded files; storage keeps random names with detected raster-image or inert `.bin` extensions.

## Compatibility with Filament 5

This implements the FilePond UI and image-editor path, **not full Filament 5 API/behavior parity**. Deliberate differences and remaining work:

- Filename preservation/custom naming, separate original-name storage, per-file visibility, `MoveFiles()`, `StoreFiles(false)`, and metadata-fetch controls are not implemented. DotBlaze's current form persistence contract returns string paths, not temporary-upload objects.
- Path-tampering protection stays enabled; there is no unsafe opt-out or additional trusted-path callback.
- Server image-dimension/aspect-ratio rules and automatic aspect-ratio-mismatch editor opening are not implemented.
- Options use C# values, not Filament's PHP closure utility injection. Loading placeholders accept text, not custom views.
- Retained files and new uploads can be reordered within their respective groups; persistence currently appends new files after retained paths. Interleaving the two groups is not preserved.
- Private disks without usable URLs display file names without image previews. Preview URLs require same-origin access or appropriate CORS.
- Visual styling follows DotBlaze's panel theme, not a pixel-identical copy of Filament.

[View FormShowcaseResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Forms/FormShowcaseResource.cs)
