using System.Buffers.Binary;
using FluentValidation;

namespace DotBlaze;

/// <summary>
/// Rules for uploaded files (<see cref="IFormFile"/>, and <see cref="LiveFile"/> in live components). Like FluentValidation's own
/// rules they accept a missing file: add <c>NotNull()</c> to require one.
/// </summary>
public static class FileRules
{
    /// <summary>The largest size, in kilobytes (1024 bytes).</summary>
    public static IRuleBuilderOptions<T, IFormFile?> MaxKilobytes<T>(this IRuleBuilder<T, IFormFile?> rule, long kilobytes) => rule.Size(Upload.From, null, kilobytes);
    /// <inheritdoc cref="MaxKilobytes{T}(IRuleBuilder{T, IFormFile?}, long)"/>
    public static IRuleBuilderOptions<T, LiveFile?> MaxKilobytes<T>(this IRuleBuilder<T, LiveFile?> rule, long kilobytes) => rule.Size(Upload.From, null, kilobytes);

    /// <summary>The smallest size, in kilobytes (1024 bytes).</summary>
    public static IRuleBuilderOptions<T, IFormFile?> MinKilobytes<T>(this IRuleBuilder<T, IFormFile?> rule, long kilobytes) => rule.Size(Upload.From, kilobytes, null);
    /// <inheritdoc cref="MinKilobytes{T}(IRuleBuilder{T, IFormFile?}, long)"/>
    public static IRuleBuilderOptions<T, LiveFile?> MinKilobytes<T>(this IRuleBuilder<T, LiveFile?> rule, long kilobytes) => rule.Size(Upload.From, kilobytes, null);

    /// <summary>
    /// The file is one of these types: <c>Mimes("jpg", "pdf")</c>. Both the extension of its name and its first bytes must match,
    /// so a renamed file is refused. Types without a signature, such as csv, throw here: use <c>Extensions</c>.
    /// </summary>
    public static IRuleBuilderOptions<T, IFormFile?> Mimes<T>(this IRuleBuilder<T, IFormFile?> rule, params string[] types) => rule.Types(Upload.From, types);
    /// <inheritdoc cref="Mimes{T}(IRuleBuilder{T, IFormFile?}, string[])"/>
    public static IRuleBuilderOptions<T, LiveFile?> Mimes<T>(this IRuleBuilder<T, LiveFile?> rule, params string[] types) => rule.Types(Upload.From, types);

    /// <summary>A JPEG, PNG, GIF, BMP, or WebP image, by its extension and first bytes. SVG is not accepted: it can contain scripts.</summary>
    public static IRuleBuilderOptions<T, IFormFile?> Image<T>(this IRuleBuilder<T, IFormFile?> rule) => rule.Types(Upload.From, FileTypes.Images, "'{PropertyName}' must be an image.");
    /// <inheritdoc cref="Image{T}(IRuleBuilder{T, IFormFile?})"/>
    public static IRuleBuilderOptions<T, LiveFile?> Image<T>(this IRuleBuilder<T, LiveFile?> rule) => rule.Types(Upload.From, FileTypes.Images, "'{PropertyName}' must be an image.");

    /// <summary>The extension of the file's name is one of these. This says nothing about the contents.</summary>
    public static IRuleBuilderOptions<T, IFormFile?> Extensions<T>(this IRuleBuilder<T, IFormFile?> rule, params string[] extensions) => rule.Named(Upload.From, extensions);
    /// <inheritdoc cref="Extensions{T}(IRuleBuilder{T, IFormFile?}, string[])"/>
    public static IRuleBuilderOptions<T, LiveFile?> Extensions<T>(this IRuleBuilder<T, LiveFile?> rule, params string[] extensions) => rule.Named(Upload.From, extensions);

    /// <summary>
    /// The size of an image in pixels; <paramref name="ratio"/> is width divided by height, e.g. <c>16 / 9.0</c>.
    /// Fails for a file that is not a JPEG, PNG, GIF, BMP, or WebP image.
    /// </summary>
    public static IRuleBuilderOptions<T, IFormFile?> Dimensions<T>(this IRuleBuilder<T, IFormFile?> rule, int? width = null, int? height = null,
        int? minWidth = null, int? minHeight = null, int? maxWidth = null, int? maxHeight = null, double? ratio = null) =>
        rule.Pixels(Upload.From, width, height, minWidth, minHeight, maxWidth, maxHeight, ratio);
    /// <inheritdoc cref="Dimensions{T}(IRuleBuilder{T, IFormFile?}, int?, int?, int?, int?, int?, int?, double?)"/>
    public static IRuleBuilderOptions<T, LiveFile?> Dimensions<T>(this IRuleBuilder<T, LiveFile?> rule, int? width = null, int? height = null,
        int? minWidth = null, int? minHeight = null, int? maxWidth = null, int? maxHeight = null, double? ratio = null) =>
        rule.Pixels(Upload.From, width, height, minWidth, minHeight, maxWidth, maxHeight, ratio);

    sealed record Upload(string Name, long Size, Func<Stream> Open)
    {
        public static Upload From(IFormFile file) => new(file.FileName, file.Length, file.OpenReadStream);
        public static Upload From(LiveFile file) => new(file.Name, file.Size, file.OpenRead);
        public string Extension => Path.GetExtension(Name).TrimStart('.').ToLowerInvariant();
    }

    static IRuleBuilderOptions<T, TFile?> Check<T, TFile>(this IRuleBuilder<T, TFile?> rule, Func<TFile, Upload> read, Func<Upload, bool> valid, string message) where TFile : class =>
        rule.Must(file => file is null || valid(read(file))).WithMessage(message);

    static IRuleBuilderOptions<T, TFile?> Size<T, TFile>(this IRuleBuilder<T, TFile?> rule, Func<TFile, Upload> read, long? min, long? max) where TFile : class =>
        rule.Check(read, f => f.Size >= (min ?? 0) * 1024 && (max is null || f.Size <= max * 1024),
            max is null ? $"'{{PropertyName}}' must be at least {min} kilobytes." : $"'{{PropertyName}}' must not be greater than {max} kilobytes.");

    static IRuleBuilderOptions<T, TFile?> Named<T, TFile>(this IRuleBuilder<T, TFile?> rule, Func<TFile, Upload> read, string[] extensions) where TFile : class
    {
        var allowed = Normalize(extensions);
        return rule.Check(read, f => allowed.Contains(f.Extension), $"'{{PropertyName}}' must have one of these extensions: {string.Join(", ", allowed)}.");
    }

    static IRuleBuilderOptions<T, TFile?> Types<T, TFile>(this IRuleBuilder<T, TFile?> rule, Func<TFile, Upload> read, string[] types, string? message = null) where TFile : class
    {
        var allowed = Normalize(types);
        if (allowed.FirstOrDefault(t => !FileTypes.Known(t)) is { } unknown)
            throw new ArgumentException($"\"{unknown}\" files cannot be recognized by their contents. Use Extensions(\"{unknown}\") to check only the file's name.", nameof(types));
        return rule.Check(read, f =>
        {
            if (!allowed.Select(FileTypes.Canonical).Contains(FileTypes.Canonical(f.Extension))) return false;
            using var stream = f.Open();
            return FileTypes.Matches(f.Extension, stream);
        }, message ?? $"'{{PropertyName}}' must be a file of type: {string.Join(", ", allowed)}.");
    }

    static IRuleBuilderOptions<T, TFile?> Pixels<T, TFile>(this IRuleBuilder<T, TFile?> rule, Func<TFile, Upload> read, int? width, int? height,
        int? minWidth, int? minHeight, int? maxWidth, int? maxHeight, double? ratio) where TFile : class =>
        rule.Check(read, f =>
        {
            using var stream = f.Open();
            return FileTypes.ImageSize(stream) is var (w, h)
                && (width is null || w == width) && (height is null || h == height)
                && w >= (minWidth ?? 0) && h >= (minHeight ?? 0) && w <= (maxWidth ?? int.MaxValue) && h <= (maxHeight ?? int.MaxValue)
                // One pixel of rounding, as images are resized to whole pixels.
                && (ratio is not { } r || Math.Abs(w - h * r) <= Math.Max(1, r));
        }, "'{PropertyName}' has invalid image dimensions.");

    static string[] Normalize(string[] values)
    {
        if (values.Length == 0) throw new ArgumentException("Name at least one file type.", nameof(values));
        return [.. values.Select(v => v.TrimStart('.').ToLowerInvariant())];
    }
}

/// <summary>Recognizes files by their first bytes.</summary>
internal static class FileTypes
{
    public static readonly string[] Images = ["jpg", "jpeg", "png", "gif", "bmp", "webp"];

    static readonly Dictionary<string, Func<byte[], bool>> Signatures = new()
    {
        ["jpg"] = b => Starts(b, 0xFF, 0xD8, 0xFF),
        ["png"] = b => Starts(b, 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A),
        ["gif"] = b => Text(b, 0, "GIF87a") || Text(b, 0, "GIF89a"),
        ["bmp"] = b => Text(b, 0, "BM"),
        ["webp"] = b => Text(b, 0, "RIFF") && Text(b, 8, "WEBP"),
        ["avif"] = b => Text(b, 4, "ftypavif") || Text(b, 4, "ftypavis"),
        ["tif"] = b => Starts(b, 0x49, 0x49, 0x2A, 0) || Starts(b, 0x4D, 0x4D, 0, 0x2A),
        ["pdf"] = b => Text(b, 0, "%PDF-"),
        ["zip"] = Zip, ["docx"] = Zip, ["xlsx"] = Zip, ["pptx"] = Zip, ["odt"] = Zip, ["ods"] = Zip, ["odp"] = Zip, ["epub"] = Zip,
        ["doc"] = Office, ["xls"] = Office, ["ppt"] = Office,
        ["gz"] = b => Starts(b, 0x1F, 0x8B),
        ["7z"] = b => Starts(b, 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C),
        ["mp3"] = b => Text(b, 0, "ID3") || (b.Length > 1 && b[0] == 0xFF && (b[1] & 0xE6) == 0xE2),   // frame sync, layer III
        ["wav"] = b => Text(b, 0, "RIFF") && Text(b, 8, "WAVE"),
        ["ogg"] = b => Text(b, 0, "OggS"),
        ["flac"] = b => Text(b, 0, "fLaC"),
        ["mp4"] = b => Text(b, 4, "ftyp"), ["m4a"] = b => Text(b, 4, "ftyp"), ["m4v"] = b => Text(b, 4, "ftyp"), ["mov"] = b => Text(b, 4, "ftyp") || Text(b, 4, "moov"),
        ["webm"] = Matroska, ["mkv"] = Matroska,
    };

    public static string Canonical(string extension) => extension switch { "jpeg" => "jpg", "tiff" => "tif", _ => extension };
    public static bool Known(string extension) => Signatures.ContainsKey(Canonical(extension));

    public static bool Matches(string extension, Stream stream) => Signatures.TryGetValue(Canonical(extension), out var matches) && matches(Read(stream, 16));

    /// <summary>Width and height in pixels, or null if it is not a complete JPEG, PNG, GIF, BMP, or WebP header.</summary>
    public static (int Width, int Height)? ImageSize(Stream stream)
    {
        var b = Read(stream, 30);
        if (Signatures["png"](b) && b.Length >= 24)
            return Size(BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(16)), BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(20)));
        if (Signatures["gif"](b) && b.Length >= 10) return Size(Little16(b, 6), Little16(b, 8));
        if (Signatures["bmp"](b) && b.Length >= 26)   // a negative height means the rows are stored top down
            return Size(BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(18)), Math.Abs((long)BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(22))));
        if (Signatures["webp"](b) && b.Length >= 30)
        {
            if (Text(b, 12, "VP8X")) return Size((b[24] | b[25] << 8 | b[26] << 16) + 1, (b[27] | b[28] << 8 | b[29] << 16) + 1);
            if (Text(b, 12, "VP8L")) return Size((b[21] | (b[22] & 0x3F) << 8) + 1, (b[22] >> 6 | b[23] << 2 | (b[24] & 0x0F) << 10) + 1);
            if (Text(b, 12, "VP8 ")) return Size(Little16(b, 26) & 0x3FFF, Little16(b, 28) & 0x3FFF);
        }
        return Signatures["jpg"](b) ? JpegSize(new BufferedStream(new Prefixed(b.AsMemory(2), stream))) : null;
    }

    static (int, int)? JpegSize(Stream stream)
    {
        // Segments: FF, marker, two bytes of length (which count themselves), data. A "start of frame" segment holds the size.
        for (var i = 0; i < 10_000; i++)
        {
            if (stream.ReadByte() != 0xFF) return null;
            int marker;
            do marker = stream.ReadByte(); while (marker == 0xFF);
            if (marker is 0x01 or >= 0xD0 and <= 0xD7) continue;   // no data
            if (marker is -1 or 0xD9 or 0xDA) return null;   // the image data starts before any size
            var length = (stream.ReadByte() << 8 | stream.ReadByte()) - 2;
            if (length < 0) return null;
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                var frame = Read(stream, 5);
                return frame.Length < 5 ? null : Size(frame[3] << 8 | frame[4], frame[1] << 8 | frame[2]);
            }
            if (Read(stream, length).Length < length) return null;
        }
        return null;
    }

    static (int, int)? Size(long width, long height) => width is > 0 and <= int.MaxValue && height is > 0 and <= int.MaxValue ? ((int)width, (int)height) : null;
    static int Little16(byte[] b, int at) => b[at] | b[at + 1] << 8;
    static bool Starts(byte[] b, params byte[] signature) => b.AsSpan().StartsWith(signature);
    static bool Text(byte[] b, int at, string text) => b.Length >= at + text.Length && System.Text.Encoding.ASCII.GetString(b, at, text.Length) == text;
    static bool Zip(byte[] b) => Starts(b, 0x50, 0x4B, 3, 4) || Starts(b, 0x50, 0x4B, 5, 6);   // the second is an empty archive
    static bool Office(byte[] b) => Starts(b, 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1);
    static bool Matroska(byte[] b) => Starts(b, 0x1A, 0x45, 0xDF, 0xA3);

    static byte[] Read(Stream stream, int count)
    {
        var buffer = new byte[count];
        return buffer[..stream.ReadAtLeast(buffer, count, throwOnEndOfStream: false)];
    }

    /// <summary>Bytes that were already read, followed by the rest of the stream.</summary>
    sealed class Prefixed(ReadOnlyMemory<byte> prefix, Stream rest) : Stream
    {
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (prefix.Length == 0) return rest.Read(buffer, offset, count);
            var n = Math.Min(count, prefix.Length);
            prefix[..n].CopyTo(buffer.AsMemory(offset));
            prefix = prefix[n..];
            return n;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
