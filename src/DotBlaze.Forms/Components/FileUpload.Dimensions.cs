using System.Buffers.Binary;

namespace DotBlaze.Forms.Components;

public sealed partial class FileUpload
{
    int minWidth = 1, minHeight = 1, maxWidth = int.MaxValue, maxHeight = int.MaxValue;
    double? requiredRatio;

    public FileUpload ImageDimensions(int minWidth = 1, int minHeight = 1, int maxWidth = int.MaxValue, int maxHeight = int.MaxValue)
    {
        if (minWidth < 1 || minHeight < 1 || maxWidth < minWidth || maxHeight < minHeight)
            throw new ArgumentException("Use positive, ordered image dimensions.");
        (this.minWidth, this.minHeight, this.maxWidth, this.maxHeight) = (minWidth, minHeight, maxWidth, maxHeight);
        checkDimensions = true;
        return ImagesOnly ? this : Image();
    }

    bool checkDimensions;
    public FileUpload ImageAspectRatio(string ratio)
    {
        requiredRatio = ParseRatio(ratio);
        checkDimensions = true;
        return ImagesOnly ? this : Image();
    }

    string? ValidateDimensions(Stream input, string extension)
    {
        try
        {
            var (width, height) = Dimensions(input, extension);
            if (width <= 0 || height <= 0) return "Invalid image dimensions.";
            if (width < minWidth || width > maxWidth || height < minHeight || height > maxHeight)
                return $"Image dimensions {width} × {height} are outside the allowed range.";
            if (requiredRatio is double ratio && Math.Abs(width / (double)height - ratio) > ratio * 1e-9)
                return "Image aspect ratio does not match.";
            return null;
        }
        catch (EndOfStreamException) { return "Incomplete image header."; }
    }

    // Read encoded pixel dimensions without decompressing untrusted image data.
    static (int Width, int Height) Dimensions(Stream input, string extension)
    {
        Span<byte> header = stackalloc byte[30];
        if (extension == ".png")
        {
            input.ReadExactly(header[..24]);
            if (!header[12..16].SequenceEqual("IHDR"u8) || BinaryPrimitives.ReadInt32BigEndian(header[8..]) != 13) return default;
            return (BinaryPrimitives.ReadInt32BigEndian(header[16..]), BinaryPrimitives.ReadInt32BigEndian(header[20..]));
        }
        if (extension == ".gif")
        {
            input.ReadExactly(header[..10]);
            return (BinaryPrimitives.ReadUInt16LittleEndian(header[6..]), BinaryPrimitives.ReadUInt16LittleEndian(header[8..]));
        }
        if (extension == ".webp")
        {
            input.ReadExactly(header[..25]);
            if (header[12..16].SequenceEqual("VP8L"u8) && header[20] == 0x2f)
            {
                var bits = BinaryPrimitives.ReadUInt32LittleEndian(header[21..]);
                return (1 + (int)(bits & 16383), 1 + (int)((bits >> 14) & 16383));
            }
            input.ReadExactly(header[25..]);
            if (header[12..16].SequenceEqual("VP8X"u8))
                return (1 + UInt24(header[24..]), 1 + UInt24(header[27..]));
            if (header[12..16].SequenceEqual("VP8 "u8) && header[23] == 0x9d && header[24] == 1 && header[25] == 0x2a)
                return (BinaryPrimitives.ReadUInt16LittleEndian(header[26..]) & 16383, BinaryPrimitives.ReadUInt16LittleEndian(header[28..]) & 16383);
            return default;
        }
        if (extension != ".jpg") return default;
        input.ReadExactly(header[..2]);
        Span<byte> buffer = stackalloc byte[1024];
        while (input.ReadByte() == 0xff)
        {
            int marker;
            do { marker = input.ReadByte(); } while (marker == 0xff);
            if (marker is -1 or 0 or 0xda or 0xd9) break;
            input.ReadExactly(header[..2]);
            var remaining = BinaryPrimitives.ReadUInt16BigEndian(header) - 2;
            if (remaining < 0) break;
            if (marker is >= 0xc0 and <= 0xcf and not (0xc4 or 0xc8 or 0xcc))
            {
                if (remaining < 6) break;
                input.ReadExactly(header[..6]);
                if (header[5] == 0 || remaining != 6 + header[5] * 3) break;
                return (BinaryPrimitives.ReadUInt16BigEndian(header[3..]), BinaryPrimitives.ReadUInt16BigEndian(header[1..]));
            }
            while (remaining > 0)
            {
                var count = Math.Min(remaining, buffer.Length);
                input.ReadExactly(buffer[..count]);
                remaining -= count;
            }
        }
        return default;
    }

    static int UInt24(ReadOnlySpan<byte> bytes) => bytes[0] | bytes[1] << 8 | bytes[2] << 16;
}
