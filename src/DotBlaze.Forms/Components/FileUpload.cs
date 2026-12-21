using Microsoft.AspNetCore.Http;
using System.Text.Json;

namespace DotBlaze.Forms.Components;

public sealed partial class FileUpload : Field<FileUpload>
{
    FileUpload(string name) : base(name) { InputType = "file"; }
    public static FileUpload Make(string name) => new(name);
    public bool IsMultiple { get; private set; }
    public int MaximumFiles { get; private set; } = 10;
    public FileUpload Multiple(bool enabled = true) { IsMultiple = enabled; DefaultValue = enabled ? "[]" : ""; return this; }
    public bool IsReorderable { get; private set; }
    public string ImagePreviewHeightValue { get; private set; } = "8rem";
    public string? PanelLayoutName { get; private set; }
    public bool IsDownloadable { get; private set; }
    /// <summary>Multiple files can be reordered with move buttons.</summary>
    public FileUpload Reorderable(bool enabled = true) { IsReorderable = enabled; return this; }
    public FileUpload ImagePreviewHeight(string height) { if (!System.Text.RegularExpressions.Regex.IsMatch(height, @"^\d+(\.\d+)?(px|rem|em)?$")) throw new ArgumentException("Use a CSS length such as 8rem."); ImagePreviewHeightValue = height; return this; }
    /// <summary>"grid" shows multiple files as tiles instead of a list.</summary>
    public FileUpload PanelLayout(string layout) { PanelLayoutName = layout is "grid" or "integrated" or "compact" ? layout : throw new ArgumentException("Use grid, integrated or compact."); return this; }
    /// <summary>Stored files get a download link.</summary>
    public FileUpload Downloadable(bool enabled = true) { IsDownloadable = enabled; return this; }
    /// <summary>The public URL of a stored file, or null when the disk has no URLs.</summary>
    public string? FileUrl(string path)
    {
        try { return Storage.Disk(DiskName).Url(path); }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or ArgumentException) { return null; }
    }
    public bool IsImagePath(string path) => ImagesOnly || System.IO.Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp";
    public FileUpload MaxFiles(int count) { ArgumentOutOfRangeException.ThrowIfLessThan(count, 1); MaximumFiles = count; return this; }
    public List<string> Paths(string value) => IsMultiple ? (string.IsNullOrWhiteSpace(value) ? [] : JsonSerializer.Deserialize<List<string>>(value) ?? throw new FormatException("Invalid file list.")) : string.IsNullOrEmpty(value) ? [] : [value];
    public override string ReadValue(object? value) => IsMultiple ? value is string text ? (text.Length == 0 ? "[]" : text) : JsonSerializer.Serialize(value ?? Array.Empty<string>()) : base.ReadValue(value);
    public override object? ConvertValue(string value, Type type) => IsMultiple ? type == typeof(string) ? JsonSerializer.Serialize(Paths(value)) : JsonSerializer.Deserialize(JsonSerializer.Serialize(Paths(value)), type) : base.ConvertValue(value, type);
    public override string? Validate(string value, IReadOnlyDictionary<string, string> state)
    {
        if (!IsMultiple) return base.Validate(value, state);
        try
        {
            var paths = Paths(value);
            if (paths.Any(string.IsNullOrWhiteSpace) || paths.Distinct().Count() != paths.Count) return "Invalid file list.";
            return ValidateCount(paths.Count) ?? base.Validate(value, state);
        }
        catch (Exception e) when (e is JsonException or FormatException) { return "Invalid file list."; }
    }
    public string? DiskName { get; private set; }
    public string DirectoryName { get; private set; } = "panel";
    public long MaximumBytes { get; private set; } = 12 * 1024 * 1024;
    public bool ImagesOnly { get; private set; }
    public IReadOnlyList<string> AcceptedTypes { get; private set; } = [];
    public FileUpload Disk(string name) { DiskName = name; return this; }
    Func<string, string>? fileNamePrefix;
    public FileUpload FileNamePrefixUsing(Func<string, string> prefix) { fileNamePrefix = prefix; return this; }
    public string? ValidateRetention(IReadOnlyCollection<string> original, IReadOnlyCollection<string> retained, int incoming)
    {
        if (!IsDeletable && (original.Except(retained).Any() || !IsMultiple && original.Count > 0 && incoming > 0))
            return "Stored files cannot be removed or replaced.";
        return null;
    }
    public FileUpload Directory(string path)
    {
        if (path.Split('/', '\\').Any(p => p is ".." or ".") || Path.IsPathRooted(path)) throw new ArgumentException("Use a relative storage directory.");
        DirectoryName = path.Trim('/'); return this;
    }
    public FileUpload MaxSize(long kilobytes) { ArgumentOutOfRangeException.ThrowIfLessThan(kilobytes, 1); MaximumBytes = checked(kilobytes * 1024); return this; }
    public FileUpload Image() { ImagesOnly = true; AcceptedTypes = ["image/png", "image/jpeg", "image/gif", "image/webp"]; return this; }
    public FileUpload AcceptedFileTypes(params string[] types) { AcceptedTypes = types; return this; }
    public string? ValidateFile(LiveFile file)
    {
        return ValidateFile(file.Size, file.ContentType, file.OpenRead);
    }
    public string? ValidateFile(IFormFile file)
    {
        return ValidateFile(file.Length, file.ContentType, file.OpenReadStream);
    }
    string? ValidateFile(long size, string contentType, Func<Stream> open)
    {
        if (size < MinimumBytes) return $"File must be at least {MinimumBytes / 1024} KB.";
        if (size > MaximumBytes) return $"File must be at most {MaximumBytes / 1024} KB.";
        if (ImagesOnly)
        {
            string? extension;
            using (var stream = open()) extension = ImageExtension(stream);
            if (extension is null) return "Upload a PNG, JPEG, GIF, or WebP image.";
            if (checkDimensions)
            {
                using var stream = open();
                if (ValidateDimensions(stream, extension) is { } error) return error;
            }
        }
        if (AcceptedTypes.Count > 0 && !AcceptedTypes.Any(t => t == contentType || t.EndsWith("/*") && contentType.StartsWith(t[..^1], StringComparison.Ordinal))) return "This file type is not allowed.";
        return null;
    }
    public async Task<string> Store(LiveFile file)
    {
        string? extension;
        using (var header = file.OpenRead()) extension = ImageExtension(header);
        await using var content = file.OpenRead();
        return await Store(content, extension, file.Name);
    }
    public async Task<string> Store(IFormFile file)
    {
        string? extension;
        using (var header = file.OpenReadStream()) extension = ImageExtension(header);
        await using var content = file.OpenReadStream();
        return await Store(content, extension, file.FileName);
    }
    async Task<string> Store(Stream content, string? extension, string originalName)
    {
        // Arbitrary uploads use an inert extension; client names never become public executable files.
        var prefix = "";
        if (fileNamePrefix != null)
        {
            var value = fileNamePrefix(originalName);
            if (value == null || !System.Text.RegularExpressions.Regex.IsMatch(value, @"\A[a-zA-Z0-9_-]{1,64}\z"))
                throw new ArgumentException("Use 1–64 letters, digits, underscores or hyphens for the file prefix.");
            prefix = value + "-";
        }
        var path = $"{DirectoryName}/{prefix}{Guid.NewGuid():N}{extension ?? ".bin"}".TrimStart('/');
        var disk = Storage.Disk(DiskName);
        try { await disk.Put(path, content); }
        catch { await disk.Delete(path); throw; }
        return path;
    }
    static string? ImageExtension(Stream stream)
    {
        Span<byte> header = stackalloc byte[12];
        var count = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        if (count >= 8 && header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return ".png";
        if (count >= 3 && header[0] == 255 && header[1] == 216 && header[2] == 255) return ".jpg";
        if (count >= 6 && (header[..6].SequenceEqual("GIF87a"u8) || header[..6].SequenceEqual("GIF89a"u8))) return ".gif";
        if (count >= 12 && header[..4].SequenceEqual("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8)) return ".webp";
        return null;
    }
}
