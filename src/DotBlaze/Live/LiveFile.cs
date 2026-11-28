using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.DataProtection;

namespace DotBlaze;

/// <summary>
/// A file uploaded to a live component (Livewire's TemporaryUploadedFile). The browser uploads it to
/// <c>/_live/upload</c> as soon as it is chosen; it waits in storage/app/live-tmp until you store it.
/// Validate it like any property (e.g. <c>r.Field(x => x.Photo).Must(f => f is null || f.Size &lt; 1_048_576)</c>).
/// </summary>
[JsonConverter(typeof(LiveFileConverter))]
public sealed class LiveFile
{
    internal LiveFile(string token, string tempPath, string name, long size, string contentType)
    {
        Token = token;
        TempPath = tempPath;
        Name = name;
        Size = size;
        ContentType = contentType;
    }

    internal string Token { get; }
    internal string TempPath { get; }

    /// <summary>The file name sent by the browser (not trusted: do not use it as a path).</summary>
    public string Name { get; }
    public long Size { get; }
    public string ContentType { get; }
    public string Extension => Path.GetExtension(Name).ToLowerInvariant();
    /// <summary>Whether the file has a PNG, JPEG, GIF, or WebP signature, independent of the client's MIME type.</summary>
    public bool IsImage => PreviewContentType() is not null;

    public Stream OpenRead() => File.OpenRead(TempPath);

    /// <summary>A signed URL for previewing a temporary PNG, JPEG, GIF, or WebP image. Expires with this upload.</summary>
    public string TemporaryUrl() => "/_live/preview?token=" + Uri.EscapeDataString(Token);

    internal string? PreviewContentType()
    {
        using var stream = OpenRead();
        Span<byte> header = stackalloc byte[12];
        var read = stream.Read(header);
        if (read >= 8 && header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return "image/png";
        if (read >= 3 && header[0] == 255 && header[1] == 216 && header[2] == 255) return "image/jpeg";
        if (read >= 6 && (header[..6].SequenceEqual("GIF87a"u8) || header[..6].SequenceEqual("GIF89a"u8))) return "image/gif";
        if (read >= 12 && header[..4].SequenceEqual("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8)) return "image/webp";
        return null;
    }

    /// <summary>Store under a random name in <paramref name="directory"/> on a disk; returns the path on the disk.</summary>
    public Task<string> Store(string directory, string? disk = null) => StoreAs(directory, Str.Random(40) + SafeExtension(), disk);

    public async Task<string> StoreAs(string directory, string name, string? disk = null)
    {
        var path = $"{directory.Trim('/')}/{name}".TrimStart('/');
        await using (var stream = OpenRead()) await Storage.Disk(disk).Put(path, stream);
        File.Delete(TempPath);
        return path;
    }

    // Detected raster images must never retain a client-supplied executable extension (e.g. .html).
    string SafeExtension() => PreviewContentType() switch
    {
        "image/png" => ".png",
        "image/jpeg" => ".jpg",
        "image/gif" => ".gif",
        "image/webp" => ".webp",
        _ => Extension.Length is > 1 and <= 10 && Extension[1..].All(char.IsAsciiLetterOrDigit) ? Extension : "",
    };
}

/// <summary>Temporary uploads: stored under storage/app/live-tmp, referenced by a signed, expiring token.</summary>
internal sealed class LiveUploads(IDataProtectionProvider protection, IHostEnvironment env, IConfiguration config)
{
    readonly ExpiringProtector protector = new(protection, "DotBlaze.Live.Upload");

    string Directory_ => config["live:upload_path"] ?? Path.Combine(env.ContentRootPath, "storage", "app", "live-tmp");
    public long MaxBytes => config.GetValue("live:upload_max_kb", 12288L) * 1024;
    static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    public async Task<LiveFile> Save(IFormFile file)
    {
        Directory.CreateDirectory(Directory_);
        CleanUp();
        var name = Str.Random(40);
        var path = Path.Combine(Directory_, name);
        await using (var target = File.Create(path)) await file.CopyToAsync(target);
        File.SetLastWriteTimeUtc(path, Date.UtcNow.UtcDateTime);

        var meta = JsonSerializer.Serialize(new Meta(name, Path.GetFileName(file.FileName), file.Length, file.ContentType ?? "application/octet-stream"));
        var token = protector.Protect(meta, Lifetime);
        return new LiveFile(token, path, Path.GetFileName(file.FileName), file.Length, file.ContentType ?? "application/octet-stream");
    }

    /// <summary>The file for a token, or null if the token is invalid, expired, or its file is gone.</summary>
    public LiveFile? Find(string token)
    {
        try
        {
            var meta = JsonSerializer.Deserialize<Meta>(protector.Unprotect(token))!;
            var path = Path.Combine(Directory_, meta.File);
            return File.Exists(path) ? new LiveFile(token, path, meta.Name, meta.Size, meta.ContentType) : null;
        }
        catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or JsonException or FormatException) { return null; }
    }

    // Opportunistic cleanup of abandoned uploads (like Livewire's temporary file cleanup).
    void CleanUp()
    {
        foreach (var file in Directory.EnumerateFiles(Directory_))
            if (File.GetLastWriteTimeUtc(file) < Date.UtcNow.UtcDateTime - Lifetime)
                try { File.Delete(file); } catch (IOException) { }
    }

    sealed record Meta(string File, string Name, long Size, string ContentType);
}

/// <summary>In the snapshot, a LiveFile is its signed token.</summary>
internal sealed class LiveFileConverter : JsonConverter<LiveFile>
{
    public override LiveFile? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        var token = reader.GetString() ?? "";
        return Facade.Resolve<LiveUploads>().Find(token) ?? throw new LiveException("The uploaded file has expired or is invalid. Please upload it again.");
    }

    public override void Write(Utf8JsonWriter writer, LiveFile value, JsonSerializerOptions options) => writer.WriteStringValue(value.Token);
}

/// <summary>A request the component cannot handle (tampered snapshot, locked property, unknown action); answered with 4xx.</summary>
public sealed class LiveException(string message, int status = StatusCodes.Status400BadRequest) : Exception(message)
{
    public int Status => status;
}
