# File Storage

- [Introduction](#introduction)
- [Complete Example: Store and Read a File](#complete-example)
- [Configuration](#configuration)
    - [The Local Driver](#the-local-driver)
    - [The Public Disk](#the-public-disk)
    - [Amazon S3 and MinIO](#amazon-s3-and-minio)
    - [Azure Blob Storage](#azure-blob-storage)
    - [SFTP](#sftp)
- [Obtaining Disk Instances](#obtaining-disk-instances)
- [Retrieving Files](#retrieving-files)
    - [File URLs](#file-urls)
    - [Temporary URLs](#temporary-urls)
    - [Downloading Files](#downloading-files)
    - [File Metadata](#file-metadata)
- [Storing Files](#storing-files)
    - [Prepending and Appending](#prepending-and-appending)
    - [Copying and Moving Files](#copying-and-moving-files)
    - [File Uploads](#file-uploads)
    - [File Visibility](#file-visibility)
- [Deleting Files](#deleting-files)
- [Directories](#directories)
- [Testing](#testing)

<a name="introduction"></a>

## Introduction

The `Storage` facade gives one API for files on the local disk, on Amazon S3 (or an S3-compatible service such as MinIO), in Azure Blob Storage, and on an SFTP server, like Laravel's `Storage` facade. Disks are configured in `config/Filesystems.cs`.

<a name="configuration"></a>

## Configuration

```csharp
public class FilesystemsConfig : ConfigFile
{
    public override object Values() => new
    {
        @default = "local",
        disks = new
        {
            local = new { driver = "local", root = "storage/app/private" },
            @public = new { driver = "local", root = "storage/app/public", url = "/storage" },
            s3 = new
            {
                driver = "s3",
                key = Env("AWS_ACCESS_KEY_ID"),
                secret = Env("AWS_SECRET_ACCESS_KEY"),
                region = "us-east-1",
                bucket = Env("AWS_BUCKET"),
                endpoint = Env("AWS_ENDPOINT"),
                use_path_style_endpoint = Env("AWS_USE_PATH_STYLE_ENDPOINT", false),
            },
        },
    };
}
```

`default` names the disk used by the `Storage` facade's own methods (default `local`). `Env("NAME")` reads a value from environment variables or `.env` (see [configuration](configuration.md)).

<a name="the-local-driver"></a>

### The Local Driver

A `local` disk stores files under its `root`. Relative roots are resolved against the application's content root. If `local` or `public` is missing from the configuration, it still works with these defaults:

| Disk | Default root | Default URL |
|---|---|---|
| `local` | `storage/app/private` | none (private) |
| `public` | `storage/app/public` | `/storage` |

Paths are always relative to the disk root. A path that would escape it, such as `../outside.txt` or `notes/../../secret`, throws an `UnauthorizedAccessException`.

<a name="the-public-disk"></a>

### The Public Disk

Files on the `public` disk are meant to be publicly accessible. DotBlaze serves the `public` disk's root as static files at the disk's `url` (default `/storage`), so there is no `storage:link` step:

```csharp
await Storage.Disk("public").Put("avatars/1.jpg", bytes);

Storage.Disk("public").Url("avatars/1.jpg");   // "/storage/avatars/1.jpg"
```

> [!NOTE]
> The files are served only when the `public` disk uses the `local` driver and its `url` is a relative path such as `/storage`. An absolute `url` (for example a CDN) is not served by the application; it is only used to build URLs.

> [!IMPORTANT]
> Files on this disk may be uploads, so they are served with `X-Content-Type-Options: nosniff`, and HTML, SVG, and XML files also get a `Content-Security-Policy` with `sandbox`: opened directly they cannot run scripts or load resources, while an SVG in an `<img>` works as usual. Put pages that need scripts in `wwwroot`. Files on S3 or behind another web server do not get these headers; serve uploads from a separate domain there.

<a name="amazon-s3-and-minio"></a>

### Amazon S3 and MinIO

The `s3` driver lives in a separate package. Install it in your application; DotBlaze loads it automatically when a disk uses `"driver": "s3"`:

```shell
dotnet add package DotBlaze.Storage.S3
```

Without the package, using an `s3` disk throws an `InvalidOperationException` that tells you which package to add.

| Key | Description |
|---|---|
| `key`, `secret` | Access key ID and secret access key. |
| `bucket` | Bucket name (required). A missing value, such as an unset `AWS_BUCKET`, throws `S3 disk needs a "bucket"`. |
| `region` | Region, default `us-east-1`. |
| `root` | Optional key prefix; every path on the disk is stored below it. |
| `endpoint` | Custom endpoint for MinIO or another S3-compatible service. Leave empty for AWS. |
| `use_path_style_endpoint` | `true` for path-style URLs (`endpoint/bucket/key`), which MinIO needs. Default `false`. |
| `url` | Optional public base URL (for example a CDN) used by `Url()`. |

A MinIO disk for local development, in `disks`:

```csharp
minio = new
{
    driver = "s3",
    endpoint = "http://localhost:9000",
    key = "minioadmin",
    secret = "minioadmin",
    bucket = "dotblaze",
    use_path_style_endpoint = true,
},
```

<a name="azure-blob-storage"></a>

### Azure Blob Storage

```shell
dotnet add package DotBlaze.Storage.Azure
```

```csharp
azure = new
{
    driver = "azure",
    account = Env("AZURE_STORAGE_ACCOUNT"),
    key = Env("AZURE_STORAGE_KEY"),
    container = "files",
},
```

| Key | Description |
|---|---|
| `account`, `key` | Storage account and one of its access keys. |
| `connection_string` | Used instead of `account` and `key`. |
| `container` | Container name (required). Create the container first. |
| `root` | Optional prefix; every path on the disk is stored below it. |
| `endpoint` | Another blob endpoint, such as the Azurite emulator: `http://127.0.0.1:10000/devstoreaccount1`. |
| `url` | Optional public base URL (for example a CDN) used by `Url()`. |

Azure sets public access per container, so `GetVisibility` and `SetVisibility` throw a `NotSupportedException`. Keep the container private and share files with `TemporaryUrl`.

<a name="sftp"></a>

### SFTP

```shell
dotnet add package DotBlaze.Storage.Sftp
```

```csharp
sftp = new
{
    driver = "sftp",
    host = Env("SFTP_HOST"),
    username = Env("SFTP_USERNAME"),
    private_key = Env("SFTP_PRIVATE_KEY"),
    host_fingerprint = Env("SFTP_HOST_FINGERPRINT"),
    root = "/var/files",
},
```

| Key | Description |
|---|---|
| `host`, `port`, `username` | The server; `port` defaults to `22`. |
| `password` | Password of the user. |
| `private_key`, `passphrase` | The private key itself, or the path to its file (relative to the application), and its passphrase. |
| `host_fingerprint` | The SHA-256 fingerprint of the server's key, as `ssh-keygen -lf` prints it (`SHA256:...`). |
| `root` | Directory on the server; every path on the disk is below it. |
| `timeout` | Seconds for connecting and for each operation, default `30`. |
| `url` | Public base URL, if a web server serves the same files. |

> [!WARNING]
> Without `host_fingerprint`, any server that answers at `host` is trusted and gets your password. Set it in production.

One connection per disk is opened on first use, shared, and opened again when it was lost. SFTP has no temporary URLs: return `Storage.Download(...)` from a [signed route](urls.md) instead.

<a name="obtaining-disk-instances"></a>

## Obtaining Disk Instances

The `Storage` facade's methods use the default disk. `Storage.Disk(name)` returns another disk as an `IFilesystem`:

```csharp
await Storage.Put("notes/a.txt", "hello");                 // default disk
await Storage.Disk("s3").Put("avatars/1.jpg", stream);     // the s3 disk
```

Using a disk that is not configured throws an `InvalidOperationException`.

<a name="retrieving-files"></a>

## Retrieving Files

```csharp
string contents = await Storage.Get("notes/a.txt");          // UTF-8 text
await using var stream = await Storage.ReadStream("notes/a.txt");

bool exists = await Storage.Exists("notes/a.txt");
long bytes = await Storage.Size("notes/a.txt");
```

<a name="file-urls"></a>

### File URLs

`Url(path)` returns the URL of a file:

```csharp
Storage.Disk("public").Url("avatars/1.jpg");   // "/storage/avatars/1.jpg"
Storage.Disk("s3").Url("avatars/1.jpg");       // "https://{bucket}.s3.{region}.amazonaws.com/avatars/1.jpg"
```

For a `local` disk the `url` key is the base; a disk without one (such as `local`) is private and `Url()` throws an `InvalidOperationException`. For `s3`, the base is the `url` key if set, otherwise the endpoint (with the bucket in the path when path-style is on), otherwise the AWS bucket URL.

<a name="temporary-urls"></a>

### Temporary URLs

`TemporaryUrl` creates a pre-signed URL that gives access to a private file until it expires. It is supported by the `s3` and `azure` drivers; other disks throw a `NotSupportedException`:

```csharp
var url = Storage.Disk("s3").TemporaryUrl("invoices/9.pdf", TimeSpan.FromMinutes(5));
```

<a name="downloading-files"></a>

### Downloading Files

`Download` returns a response that makes the browser save the file. A missing file gives a `404`:

```csharp
public async Task<IActionResult> Invoice(long id) =>
    await Storage.Download($"invoices/{id}.pdf", "invoice.pdf");
```

Without the second argument, the file's own name is used. Check that the user may see the file first.

<a name="file-metadata"></a>

### File Metadata

```csharp
DateTimeOffset changed = await Storage.LastModified("notes/a.txt");
string type = await Storage.MimeType("notes/a.txt");   // "text/plain"
```

`MimeType` comes from the file's extension on a local disk, and from the stored content type on S3. It does not look at the contents: use [file validation](validation.md#validating-files) for uploads.

<a name="storing-files"></a>

## Storing Files

`Put` writes a string (as UTF-8), a byte array, or a stream, creating directories as needed and overwriting an existing file:

```csharp
await Storage.Put("notes/a.txt", "hello");
await Storage.Put("exports/report.csv", stream);
await Storage.Disk("public").Put("avatars/1.jpg", new byte[] { 1, 2, 3 });
```

> [!NOTE]
> The byte-array overload is available on disks (`Storage.Disk(...)`), not on the `Storage` facade itself.

<a name="prepending-and-appending"></a>

### Prepending and Appending

```csharp
await Storage.Append("import.log", "Row 7 was skipped");
await Storage.Prepend("import.log", "Started", separator: "\n\n");
```

The text is separated from the existing contents by a line break, or by `separator`. The file is read and written again, so text can get lost when several processes write at the same time; use [logging](logging.md) for that.

<a name="copying-and-moving-files"></a>

### Copying and Moving Files

Both replace an existing file, and create directories as needed:

```csharp
await Storage.Copy("notes/a.txt", "backup/a.txt");
await Storage.Move("notes/a.txt", "archive/a.txt");
```

<a name="file-uploads"></a>

### File Uploads

Uploaded files (`IFormFile`) have `Store` and `StoreAs` methods. `Store` generates a random 40-character file name and keeps the original extension only when it is short and alphanumeric, so a malicious client file name cannot influence the path. Web page extensions (`.html`, `.xhtml`, `.mhtml`, ...) are stored as `.txt`. Both return the path relative to the disk:

```csharp
public async Task<IActionResult> UpdateAvatar()
{
    var path = await Request.File("avatar")!.Store("avatars", disk: "public");
    // "avatars/Xb3k...40 chars...Q9.png"

    return Back().With("avatar", Storage.Disk("public").Url(path));
}
```

`StoreAs` uses the name you give it:

```csharp
var path = await file.StoreAs("avatars", $"{Auth.Id()}.png", disk: "public");   // "avatars/1.png"
```

Without `disk:`, the default disk is used. See [retrieving uploaded files](requests.md#files).

<a name="file-visibility"></a>

### File Visibility

```csharp
await Storage.Disk("s3").SetVisibility("avatars/1.jpg", Visibility.Public);
Visibility visibility = await Storage.Disk("s3").GetVisibility("avatars/1.jpg");
```

On S3 this is the object's ACL, so the bucket must allow ACLs (new AWS buckets do not). On a local disk it is the file's permissions (`644` or `600`), which is not supported on Windows. It does not decide what DotBlaze serves: every file on the [public disk](#the-public-disk) is public.

<a name="deleting-files"></a>

## Deleting Files

```csharp
await Storage.Delete("notes/a.txt");
```

<a name="directories"></a>

## Directories

`Files(directory)` lists the files directly inside a directory (not in subdirectories), as paths relative to the disk. A missing directory gives an empty list:

```csharp
IReadOnlyList<string> files = await Storage.Files("notes");   // ["notes/a.txt"]
```

| Method | Description |
|---|---|
| `AllFiles(directory)` | Files in the directory and all its subdirectories. |
| `Directories(directory)` | Directories directly inside it. |
| `AllDirectories(directory)` | Directories at every level below it. |
| `MakeDirectory(directory)` | Create a directory. `Put` does this by itself; S3 has no empty directories, so there it does nothing. |
| `DeleteDirectory(directory)` | Delete a directory **with everything in it**. The root of the disk is refused. |

A [filesystem driver](packages.md) of your own only has to implement the first methods of `IFilesystem`. The others have a default, or throw a `NotSupportedException` until you implement them.

<a name="testing"></a>

## Testing

`Storage.Fake(disk)` swaps a disk (the default disk when no name is given) for a fresh temporary directory, and returns a `FakeFilesystem` with assertions:

```csharp
var disk = Storage.Fake("public");

IFormFile upload = new FormFile(new MemoryStream(bytes), 0, bytes.Length, "avatar", "Me.PNG");
var path = await upload.Store("avatars", disk: "public");

disk.AssertExists(path);
disk.AssertMissing("avatars/other.png");
```

Like the other fakes, it only affects the current test (async flow). A fake disk's `Url()` returns `/storage/...` paths. See [mocking](mocking.md).

<a name="complete-example"></a>

## Complete Example: Store and Read a File

Create this [Blog command](examples.md#sample-conventions); it uses a temporary fake disk, so it cannot overwrite application uploads:

```csharp
// app/Commands/StorageDemo.cs
using DotBlaze;

namespace Blog.Commands;

public class StorageDemo : Command
{
    public override string Signature => "demo:storage";
    public override async Task<int> Handle()
    {
        var disk = Storage.Fake("local");
        await Storage.Disk("local").Put("examples/hello.txt", "Hello from storage.");
        disk.AssertExists("examples/hello.txt");
        var text = await Storage.Disk("local").Get("examples/hello.txt");
        if (text != "Hello from storage.")
            throw new InvalidOperationException("Stored text did not round-trip.");
        await Storage.Disk("local").Delete("examples/hello.txt");
        disk.AssertMissing("examples/hello.txt");
        Line("Stored, read, and deleted the example file.");
        return 0;
    }
}
```

Run `dotblaze demo:storage`; expected exit code: 0. A real `local` disk is private, while `public` is served under `/storage`. For a complete multipart upload that validates image contents and uses a unique server-chosen filename, see [Images](images.md#complete-example).
