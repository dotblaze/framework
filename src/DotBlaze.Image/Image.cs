using ImageMagick;
using Microsoft.AspNetCore.Http;

namespace DotBlaze;

/// <summary>Raster image processing for JPEG, PNG, and WebP; provided by DotBlaze.Image.</summary>
public static class Image
{
    const int MaxBytes = 32 * 1024 * 1024;
    internal const long MaxPixels = 40_000_000;

    public static ImageDocument Read(byte[] contents)
    {
        ArgumentNullException.ThrowIfNull(contents);
        if (contents.Length > MaxBytes) throw new ArgumentException("Images may contain at most 32 MiB.", nameof(contents));
        // Force a raster decoder: uploads must never invoke SVG/PDF delegates or external resources.
        var format = contents.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a }) ? MagickFormat.Png
            : contents.AsSpan().StartsWith(new byte[] { 0xff, 0xd8, 0xff }) ? MagickFormat.Jpeg
            : contents.Length >= 12 && contents.AsSpan(0, 4).SequenceEqual("RIFF"u8) && contents.AsSpan(8, 4).SequenceEqual("WEBP"u8) ? MagickFormat.WebP
            : throw new ArgumentException("Only JPEG, PNG, and WebP images are supported.", nameof(contents));
        var settings = new MagickReadSettings { Format = format };
        var info = new MagickImageInfo(contents, settings);
        CheckSize(info.Width, info.Height);
        // Every frame of an animated WebP is decoded to a full canvas, so all of them count toward the pixel limit.
        if (format == MagickFormat.WebP && (long)info.Width * info.Height * contents.AsSpan().Count("ANMF"u8) > MaxPixels)
            throw new ArgumentOutOfRangeException(nameof(contents), "Animated images must have at most 40 million pixels over all frames.");
        var image = new MagickImage(contents, settings);
        try
        {
            image.AutoOrient();
            return new ImageDocument(image);
        }
        catch { image.Dispose(); throw; }
    }

    public static ImageDocument Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int count;
        while ((count = stream.Read(chunk)) > 0)
        {
            if (buffer.Length + count > MaxBytes) throw new ArgumentException("Images may contain at most 32 MiB.", nameof(stream));
            buffer.Write(chunk, 0, count);
        }
        return Read(buffer.ToArray());
    }

    public static ImageDocument Read(IFormFile upload)
    {
        ArgumentNullException.ThrowIfNull(upload);
        using var stream = upload.OpenReadStream();
        return Read(stream);
    }

    public static async Task<ImageDocument> FromStorage(string path, string? disk = null)
    {
        await using var stream = await Storage.Disk(disk).ReadStream(path);
        return Read(stream);
    }

    internal static void CheckSize(uint width, uint height)
    {
        if (width == 0 || height == 0 || (long)width * height > MaxPixels)
            throw new ArgumentOutOfRangeException(nameof(width), "Images must have positive dimensions and at most 40 million pixels.");
    }
}

/// <summary>A decoded image. Dispose after encoding or saving.</summary>
public sealed class ImageDocument : IDisposable
{
    readonly MagickImage image;
    internal ImageDocument(MagickImage image) => this.image = image;
    public int Width => checked((int)image.Width);
    public int Height => checked((int)image.Height);

    /// <summary>Fit inside the given bounds, preserving aspect ratio.</summary>
    public ImageDocument Resize(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        Image.CheckSize((uint)width, (uint)height);
        image.Resize((uint)width, (uint)height);
        return this;
    }

    public ImageDocument Crop(int x, int y, int width, int height)
    {
        if (x < 0 || y < 0 || width <= 0 || height <= 0 || (long)x + width > Width || (long)y + height > Height)
            throw new ArgumentOutOfRangeException(nameof(width), "The crop must fit inside the image.");
        image.Crop(new MagickGeometry(x, y, (uint)width, (uint)height));
        image.ResetPage();
        return this;
    }

    public ImageDocument Convert(string format)
    {
        image.Format = format.ToLowerInvariant() switch
        {
            "jpg" or "jpeg" => MagickFormat.Jpeg,
            "png" => MagickFormat.Png,
            "webp" => MagickFormat.WebP,
            _ => throw new ArgumentException("Output format must be jpeg, png, or webp.", nameof(format)),
        };
        return this;
    }

    /// <summary>Strip metadata and set encoder quality (1-100); JPEG and WebP use lossy quality.</summary>
    public ImageDocument Optimize(int quality = 80)
    {
        if (quality is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(quality));
        image.Strip();
        image.Quality = (uint)quality;
        return this;
    }

    public byte[] Encode() => image.ToByteArray();
    public async Task Save(string path, string? disk = null)
    {
        using var stream = new MemoryStream(Encode());
        await Storage.Disk(disk).Put(path, stream);
    }
    public void Dispose() => image.Dispose();
}
