# Images

- [Installation](#installation)
- [Processing Images](#processing-images)
- [Storage and Uploads](#storage-and-uploads)

<a name="installation"></a>

## Installation

Image processing is in the optional `DotBlaze.Image` package, backed by Magick.NET:

```shell
dotnet add package DotBlaze.Image
```

The facade lives in the `DotBlaze` namespace. It accepts JPEG, PNG, and WebP images, up to 32 MiB of encoded data and 40 million pixels. Other formats are rejected before decoding. An image document represents a single decoded frame.

<a name="processing-images"></a>

## Processing Images

```csharp
using var image = Image.Read(bytes);
image.Resize(1200, 800)      // fit within these bounds, preserving aspect ratio
     .Convert("webp")
     .Optimize(80);         // strip metadata and set encoder quality

byte[] result = image.Encode();
```

`Read` accepts a byte array, a stream, or an `IFormFile`. It applies EXIF orientation when decoding. Dispose the returned document after use; caller-owned streams remain open.

`Crop(x, y, width, height)` crops a rectangle inside the current image. `Width` and `Height` report the current dimensions. Invalid dimensions, out-of-bounds crops, unsupported formats, and malformed input throw.

`Convert` accepts `jpeg` (or `jpg`), `png`, and `webp`. `Optimize(quality)` accepts 1–100 and removes metadata; JPEG and WebP use lossy quality. Encoded size depends on the source and selected format.

<a name="storage-and-uploads"></a>

## Storage and Uploads

```csharp
using var image = Image.Read(Request.File("cover")!);
image.Resize(1200, 800).Convert("webp").Optimize();
await image.Save("covers/post.webp", disk: "public");

using var stored = await Image.FromStorage("covers/post.webp", disk: "public");
```

`Save` uses `Storage.Disk(disk).Put`, so local, S3, and fake disks work the same way. Choose an output filename matching the format selected with `Convert`; `Save` does not infer a format from the filename.
