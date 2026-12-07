using Microsoft.AspNetCore.Http;
using System.Text.Json;

namespace DotBlaze.Forms.Components;

public sealed class FileUpload : Field<FileUpload>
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
    public FileUpload ImagePreviewHeight(string height) { if (!System.Text.RegularExpressions.Regex.IsMatch(height, @"^\d+(\.\d+)?(px|rem|em)$")) throw new ArgumentException("Use a CSS length such as 8rem."); ImagePreviewHeightValue = height; return this; }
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
            if (IsRequired && paths.Count == 0) return $"{LabelText} is required.";
            return paths.Count > MaximumFiles ? $"Upload at most {MaximumFiles} files." : base.Validate(value, state);
        }
        catch (JsonException) { return "Invalid file list."; }
    }
    public string? DiskName { get; private set; }
    public string DirectoryName { get; private set; } = "panel";
    public long MaximumBytes { get; private set; } = 12 * 1024 * 1024;
    public bool ImagesOnly { get; private set; }
    public IReadOnlyList<string> AcceptedTypes { get; private set; } = [];
    public FileUpload Disk(string name) { DiskName = name; return this; }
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
        using var stream = file.OpenRead();
        return ValidateFile(file.Size, file.ContentType, ImageExtension(stream));
    }
    public string? ValidateFile(IFormFile file)
    {
        using var stream = file.OpenReadStream();
        return ValidateFile(file.Length, file.ContentType, ImageExtension(stream));
    }
    string? ValidateFile(long size, string contentType, string? imageExtension)
    {
        if (size > MaximumBytes) return $"File must be at most {MaximumBytes / 1024} KB.";
        if (ImagesOnly && imageExtension is null) return "Upload a PNG, JPEG, GIF, or WebP image.";
        if (AcceptedTypes.Count > 0 && !AcceptedTypes.Any(t => t == contentType || t.EndsWith("/*") && contentType.StartsWith(t[..^1], StringComparison.Ordinal))) return "This file type is not allowed.";
        return null;
    }
    public async Task<string> Store(LiveFile file)
    {
        string? extension;
        using (var header = file.OpenRead()) extension = ImageExtension(header);
        await using var content = file.OpenRead();
        return await Store(content, extension);
    }
    public async Task<string> Store(IFormFile file)
    {
        string? extension;
        using (var header = file.OpenReadStream()) extension = ImageExtension(header);
        await using var content = file.OpenReadStream();
        return await Store(content, extension);
    }
    async Task<string> Store(Stream content, string? extension)
    {
        // Arbitrary uploads use an inert extension; client names never become public executable files.
        var path = $"{DirectoryName}/{Guid.NewGuid():N}{extension ?? ".bin"}".TrimStart('/');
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
