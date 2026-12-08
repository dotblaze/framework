using System.Globalization;

namespace DotBlaze.Forms.Components;

public sealed partial class FileUpload
{
    public int MinimumFiles { get; private set; }
    public long MinimumBytes { get; private set; }
    public bool IsOpenable { get; private set; }
    public bool IsPreviewable { get; private set; } = true;
    public bool IsDeletable { get; private set; } = true;
    public bool IsPasteable { get; private set; } = true;
    public bool IsAvatar { get; private set; }
    public bool HasImageEditor { get; private set; }
    public bool HasCircleCropper { get; private set; }
    public bool ShouldOrientImages { get; private set; } = true;
    public bool ShouldAppendFiles { get; private set; }
    public int MaximumParallelUploads { get; private set; } = 2;
    public int EditorMode { get; private set; } = 1;
    public string? EditorFillColor { get; private set; }
    public int? EditorViewportWidth { get; private set; }
    public int? EditorViewportHeight { get; private set; }
    public IReadOnlyList<string?> EditorAspectRatios { get; private set; } = [null];
    public string? CropAspectRatio { get; private set; }
    public string? ResizeMode { get; private set; }
    public int? ResizeWidth { get; private set; }
    public int? ResizeHeight { get; private set; }
    public string? PanelRatio { get; private set; }
    public string LoadingPosition { get; private set; } = "right";
    public string RemovePosition { get; private set; } = "left";
    public string UploadPosition { get; private set; } = "right";
    public string ProgressPosition { get; private set; } = "right";
    public string UploadingMessageText { get; private set; } = "Uploading file...";
    public string LoadingPlaceholderText { get; private set; } = "Loading upload field...";
    public IReadOnlyDictionary<string, string> MimeTypes { get; private set; } = new Dictionary<string, string>();
    Func<string, string?>? openUrl;
    Func<string, string?>? downloadUrl;

    public FileUpload MinFiles(int count) { ArgumentOutOfRangeException.ThrowIfNegative(count); MinimumFiles = count; return this; }
    public FileUpload MinSize(long kilobytes) { ArgumentOutOfRangeException.ThrowIfNegative(kilobytes); MinimumBytes = checked(kilobytes * 1024); return this; }
    public FileUpload MaxParallelUploads(int count) { ArgumentOutOfRangeException.ThrowIfLessThan(count, 1); MaximumParallelUploads = count; return this; }
    public FileUpload Openable(bool enabled = true) { IsOpenable = enabled; return this; }
    public FileUpload Previewable(bool enabled = true) { IsPreviewable = enabled; return this; }
    public FileUpload Deletable(bool enabled = true) { IsDeletable = enabled; return this; }
    public FileUpload Pasteable(bool enabled = true) { IsPasteable = enabled; return this; }
    public FileUpload AppendFiles(bool enabled = true) { ShouldAppendFiles = enabled; return this; }
    public FileUpload OrientImagesFromExif(bool enabled = true) { ShouldOrientImages = enabled; return this; }
    public FileUpload Avatar() { IsAvatar = true; Image(); PanelLayoutName = "compact circle"; PanelRatio = "1:1"; return this; }
    public FileUpload ImageEditor(bool enabled = true) { HasImageEditor = enabled; return this; }
    public FileUpload CircleCropper(bool enabled = true) { HasCircleCropper = enabled; return this; }
    public FileUpload ImageEditorAspectRatioOptions(params string?[] ratios) { foreach (var ratio in ratios) if (ratio is not null) ParseRatio(ratio); EditorAspectRatios = ratios; return this; }
    public FileUpload ImageEditorMode(int mode) { EditorMode = mode is >= 1 and <= 3 ? mode : throw new ArgumentOutOfRangeException(nameof(mode)); return this; }
    public FileUpload ImageEditorEmptyFillColor(string color) { EditorFillColor = color; return this; }
    public FileUpload ImageEditorViewportWidth(string width) { EditorViewportWidth = Dimension(width); return this; }
    public FileUpload ImageEditorViewportHeight(string height) { EditorViewportHeight = Dimension(height); return this; }
    public FileUpload ImageCropAspectRatio(string ratio) { ParseRatio(ratio); CropAspectRatio = ratio; return this; }
    public FileUpload AutomaticallyResizeImagesMode(string mode) { ResizeMode = mode is "force" or "cover" or "contain" ? mode : throw new ArgumentException("Use force, cover or contain."); return this; }
    public FileUpload AutomaticallyResizeImagesToWidth(string width) { ResizeWidth = Dimension(width); return this; }
    public FileUpload AutomaticallyResizeImagesToHeight(string height) { ResizeHeight = Dimension(height); return this; }
    public FileUpload PanelAspectRatio(string ratio) { ParseRatio(ratio); PanelRatio = ratio; return this; }
    public FileUpload LoadingIndicatorPosition(string position) { LoadingPosition = Position(position); return this; }
    public FileUpload RemoveUploadedFileButtonPosition(string position) { RemovePosition = Position(position); return this; }
    public FileUpload UploadButtonPosition(string position) { UploadPosition = Position(position); return this; }
    public FileUpload UploadProgressIndicatorPosition(string position) { ProgressPosition = Position(position); return this; }
    public FileUpload UploadingMessage(string message) { UploadingMessageText = message; return this; }
    public FileUpload LoadingPlaceholder(string? text) { LoadingPlaceholderText = text ?? "Loading upload field..."; return this; }
    public FileUpload MimeTypeMap(IReadOnlyDictionary<string, string> types) { MimeTypes = types; return this; }
    public FileUpload GetOpenableFileUrlUsing(Func<string, string?> callback) { openUrl = callback; return this; }
    public FileUpload GetDownloadableFileUrlUsing(Func<string, string?> callback) { downloadUrl = callback; return this; }
    public string? OpenableFileUrl(string path) => SafeUrl(openUrl?.Invoke(path) ?? FileUrl(path));
    public string? DownloadableFileUrl(string path) => SafeUrl(downloadUrl?.Invoke(path) ?? FileUrl(path));
    public static string? SafeUrl(string? url) => url is not null && (url.StartsWith('/') && !url.StartsWith("//") && !url.Contains('\\') || Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http") ? url : null;
    static int Dimension(string value) => int.TryParse(value, out var n) && n is > 0 and <= 16384 ? n : throw new ArgumentException("Use a pixel dimension from 1 to 16384.");
    static string Position(string value) => value is "left" or "right" or "center" ? value : throw new ArgumentException("Use left, right or center.");
    static double ParseRatio(string value)
    {
        var parts = value.Split(':');
        if (parts.Length != 2 || !double.TryParse(parts[0], CultureInfo.InvariantCulture, out var w) || !double.TryParse(parts[1], CultureInfo.InvariantCulture, out var h) || !double.IsFinite(w / h) || w <= 0 || h <= 0) throw new ArgumentException("Use an aspect ratio such as 16:9.");
        return w / h;
    }
    public string? ValidateCount(int count) => count < MinimumFiles ? $"Upload at least {MinimumFiles} files." : count > (IsMultiple ? MaximumFiles : 1) ? $"Upload at most {(IsMultiple ? MaximumFiles : 1)} files." : IsRequired && count == 0 ? $"{LabelText} is required." : null;

    public object ClientOptions() => new
    {
        allowMultiple = IsMultiple, maxFiles = IsMultiple ? MaximumFiles : 1, maxParallelUploads = MaximumParallelUploads,
        disabled = IsDisabled || IsReadOnly, allowReorder = IsReorderable, allowRemove = IsDeletable, allowRevert = IsDeletable, allowPaste = IsPasteable,
        allowImagePreview = IsPreviewable, allowImageExifOrientation = ShouldOrientImages,
        acceptedFileTypes = AcceptedTypes, minFileSize = MinimumBytes, maxFileSize = MaximumBytes,
        itemInsertLocation = ShouldAppendFiles ? "after" : "before",
        imagePreviewHeight = ImagePreviewHeightValue, stylePanelLayout = PanelLayoutName == "grid" ? null : PanelLayoutName,
        stylePanelAspectRatio = PanelRatio is null ? (double?)null : 1 / ParseRatio(PanelRatio),
        styleLoadIndicatorPosition = LoadingPosition, styleButtonRemoveItemPosition = RemovePosition,
        styleButtonProcessItemPosition = UploadPosition, styleProgressIndicatorPosition = ProgressPosition,
        imageCropAspectRatio = CropAspectRatio, imageResizeMode = ResizeMode,
        imageResizeTargetWidth = ResizeWidth, imageResizeTargetHeight = ResizeHeight,
        allowImageResize = ResizeMode is not null, imageTransformCanvasBackgroundColor = EditorFillColor,
        editor = HasImageEditor, circle = HasCircleCropper, editorMode = EditorMode,
        editorRatios = EditorAspectRatios, editorWidth = EditorViewportWidth, editorHeight = EditorViewportHeight,
        mimeTypeMap = MimeTypes, labelFileProcessing = UploadingMessageText,
    };
}
