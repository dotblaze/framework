using System.Collections.Concurrent;
using System.Text;

namespace DotBlaze;

public interface IFilesystem
{
    Task Put(string path, Stream content);
    Task<Stream> ReadStream(string path);
    Task<bool> Exists(string path);
    Task Delete(string path);
    Task<long> Size(string path);
    /// <summary>File paths inside a directory (not recursive into deeper subdirectories if the driver does not support it).</summary>
    Task<IReadOnlyList<string>> Files(string directory = "");
    string Url(string path);
    string TemporaryUrl(string path, TimeSpan expires);

    /// <summary>File paths inside a directory and all its subdirectories.</summary>
    async Task<IReadOnlyList<string>> AllFiles(string directory = "")
    {
        var files = new List<string>(await Files(directory));
        foreach (var child in await Directories(directory)) files.AddRange(await AllFiles(child));
        return files;
    }

    /// <summary>Paths of the directories directly inside a directory.</summary>
    Task<IReadOnlyList<string>> Directories(string directory = "") => throw Unsupported(nameof(Directories));

    /// <summary>Paths of all directories below a directory.</summary>
    async Task<IReadOnlyList<string>> AllDirectories(string directory = "")
    {
        var result = new List<string>();
        foreach (var child in await Directories(directory)) result.AddRange([child, .. await AllDirectories(child)]);
        return result;
    }

    /// <summary>Create a directory. On S3, where directories only exist as part of file names, this does nothing.</summary>
    Task MakeDirectory(string directory) => throw Unsupported(nameof(MakeDirectory));

    /// <summary>Delete a directory with everything in it. The root of the disk is refused.</summary>
    Task DeleteDirectory(string directory) => throw Unsupported(nameof(DeleteDirectory));

    /// <summary>Copy a file, replacing an existing one.</summary>
    async Task Copy(string from, string to)
    {
        if (from.TrimStart('/') == to.TrimStart('/')) return;
        await using var stream = await ReadStream(from);
        await Put(to, stream);
    }

    /// <summary>Move or rename a file, replacing an existing one.</summary>
    async Task Move(string from, string to)
    {
        if (from.TrimStart('/') == to.TrimStart('/')) return;
        await Copy(from, to);
        await Delete(from);
    }

    Task<DateTimeOffset> LastModified(string path) => throw Unsupported(nameof(LastModified));

    /// <summary>The content type, from the file's extension on local disks and as stored on S3.</summary>
    Task<string> MimeType(string path) => Task.FromResult(FilesystemExtensions.MimeTypeOf(path));

    /// <summary>Who may read the file directly: file permissions on local disks (not on Windows), the object's ACL on S3.</summary>
    Task<Visibility> GetVisibility(string path) => throw Unsupported(nameof(GetVisibility));
    Task SetVisibility(string path, Visibility visibility) => throw Unsupported(nameof(SetVisibility));

    private NotSupportedException Unsupported(string method) => new($"{GetType().Name} does not support {method}.");
}

public enum Visibility { Private, Public }

public static class FilesystemExtensions
{
    public static async Task Put(this IFilesystem disk, string path, string contents)
    {
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(contents));
        await disk.Put(path, stream);
    }

    public static async Task Put(this IFilesystem disk, string path, byte[] contents)
    {
        await using var stream = new MemoryStream(contents);
        await disk.Put(path, stream);
    }

    public static async Task<string> Get(this IFilesystem disk, string path)
    {
        await using var stream = await disk.ReadStream(path);
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync();
    }

    /// <summary>Add text to the end of a file, after a <paramref name="separator"/>. A missing file is created.</summary>
    /// <remarks>The file is read and written again: with several writers at the same time, text can get lost.</remarks>
    public static Task Append(this IFilesystem disk, string path, string contents, string separator = "\n") => Join(disk, path, contents, separator, append: true);

    /// <summary>Add text to the start of a file, before a <paramref name="separator"/>. A missing file is created.</summary>
    /// <inheritdoc cref="Append" path="/remarks"/>
    public static Task Prepend(this IFilesystem disk, string path, string contents, string separator = "\n") => Join(disk, path, contents, separator, append: false);

    static async Task Join(IFilesystem disk, string path, string contents, string separator, bool append)
    {
        if (!await disk.Exists(path)) { await disk.Put(path, contents); return; }
        var existing = await disk.Get(path);
        await disk.Put(path, append ? existing + separator + contents : contents + separator + existing);
    }

    /// <summary>A response that makes the browser download the file; 404 if it does not exist.</summary>
    public static async Task<Microsoft.AspNetCore.Mvc.FileStreamResult> Download(this IFilesystem disk, string path, string? name = null)
    {
        if (!await disk.Exists(path)) throw new HttpException(StatusCodes.Status404NotFound);
        return new(await disk.ReadStream(path), await disk.MimeType(path)) { FileDownloadName = name ?? Path.GetFileName(path), EnableRangeProcessing = true };
    }

    static readonly Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider Types = new();
    internal static string MimeTypeOf(string path) => Types.TryGetContentType(path, out var type) ? type : "application/octet-stream";

    /// <summary>Store an uploaded file under a random name; returns the path relative to the disk.</summary>
    public static Task<string> Store(this IFormFile file, string directory, string? disk = null) =>
        file.StoreAs(directory, Str.Random(40) + SafeExtension(file.FileName), disk);

    public static async Task<string> StoreAs(this IFormFile file, string directory, string name, string? disk = null)
    {
        var path = $"{directory.Trim('/')}/{name}".TrimStart('/');
        await using var stream = file.OpenReadStream();
        await Storage.Disk(disk).Put(path, stream);
        return path;
    }

    // The client's file name is not trusted: only a short alphanumeric extension is kept, and web pages become plain text,
    // so an upload stored on a public disk (or bucket) can never open as a page that runs scripts.
    internal static string SafeExtension(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext is ".html" or ".htm" or ".xhtml" or ".xht" or ".shtml" or ".shtm" or ".mhtml" or ".mht" or ".hta") return ".txt";
        return ext.Length is > 1 and <= 10 && ext[1..].All(char.IsAsciiLetterOrDigit) ? ext : "";
    }
}

/// <summary>Response headers for the files of the "public" disk, which may be uploads: they never run scripts on this origin.</summary>
internal static class PublicDiskHeaders
{
    internal static void Apply(IHeaderDictionary headers, string? contentType)
    {
        headers.XContentTypeOptions = "nosniff";
        // Pages, SVG and XML can contain scripts. They keep working in <img>, but opened directly they are sandboxed.
        var type = contentType?.Split(';')[0].Trim().ToLowerInvariant() ?? "";
        if (type is "text/html" or "multipart/related" or "message/rfc822" || type.EndsWith("xml", StringComparison.Ordinal))
            headers.Append("Content-Security-Policy", "default-src 'none'; img-src data:; style-src 'unsafe-inline'; sandbox");
    }
}

/// <summary>Filesystem driver from a separate package (e.g. DotBlaze.Storage.S3).</summary>
public interface IFilesystemDriver
{
    IFilesystem Create(IConfigurationSection disk, string contentRoot);
}

public static class Storage
{
    public static IFilesystem Disk(string? name = null) => Facade.Resolve<StorageManager>().Disk(name);

    public static Task Put(string path, Stream content) => Disk().Put(path, content);
    public static Task Put(string path, string contents) => Disk().Put(path, contents);
    public static Task<string> Get(string path) => Disk().Get(path);
    public static Task<Stream> ReadStream(string path) => Disk().ReadStream(path);
    public static Task<bool> Exists(string path) => Disk().Exists(path);
    public static Task Delete(string path) => Disk().Delete(path);
    public static Task<long> Size(string path) => Disk().Size(path);
    public static Task<IReadOnlyList<string>> Files(string directory = "") => Disk().Files(directory);
    public static string Url(string path) => Disk().Url(path);
    public static string TemporaryUrl(string path, TimeSpan expires) => Disk().TemporaryUrl(path, expires);

    public static Task<IReadOnlyList<string>> AllFiles(string directory = "") => Disk().AllFiles(directory);
    public static Task<IReadOnlyList<string>> Directories(string directory = "") => Disk().Directories(directory);
    public static Task<IReadOnlyList<string>> AllDirectories(string directory = "") => Disk().AllDirectories(directory);
    public static Task MakeDirectory(string directory) => Disk().MakeDirectory(directory);
    public static Task DeleteDirectory(string directory) => Disk().DeleteDirectory(directory);
    public static Task Copy(string from, string to) => Disk().Copy(from, to);
    public static Task Move(string from, string to) => Disk().Move(from, to);
    public static Task Append(string path, string contents, string separator = "\n") => Disk().Append(path, contents, separator);
    public static Task Prepend(string path, string contents, string separator = "\n") => Disk().Prepend(path, contents, separator);
    public static Task<DateTimeOffset> LastModified(string path) => Disk().LastModified(path);
    public static Task<string> MimeType(string path) => Disk().MimeType(path);
    public static Task<Visibility> GetVisibility(string path) => Disk().GetVisibility(path);
    public static Task SetVisibility(string path, Visibility visibility) => Disk().SetVisibility(path, visibility);
    /// <summary>Return it from a controller: <c>return await Storage.Download("invoices/9.pdf", "invoice.pdf");</c></summary>
    public static Task<Microsoft.AspNetCore.Mvc.FileStreamResult> Download(string path, string? name = null) => Disk().Download(path, name);

    /// <summary>Replace a disk (default: the default disk) with a temporary folder for tests.</summary>
    public static FakeFilesystem Fake(string? disk = null)
    {
        var real = Facade.Resolve<StorageManager>();
        var name = disk ?? real.DefaultDisk;
        var fake = new FakeFilesystem(Directory.CreateTempSubdirectory("dotblaze-storage-").FullName);
        Facade.Swap(real.With(name, fake));
        return fake;
    }
}

/// <summary>Disks from config/Filesystems.cs: <c>new { @default = "local", disks = new { local = ..., @public = ..., s3 = ... } }</c>.</summary>
public class StorageManager(IConfiguration config, IHostEnvironment env)
{
    readonly ConcurrentDictionary<string, IFilesystem> disks = new();
    readonly Dictionary<string, IFilesystem> overrides = [];

    public string DefaultDisk => config["filesystems:default"] ?? "local";

    public IFilesystem Disk(string? name = null)
    {
        name ??= DefaultDisk;
        return overrides.TryGetValue(name, out var fake) ? fake : disks.GetOrAdd(name, Create);
    }

    internal StorageManager With(string name, IFilesystem disk)
    {
        var copy = new StorageManager(config, env);
        foreach (var (k, v) in overrides) copy.overrides[k] = v;
        copy.overrides[name] = disk;
        return copy;
    }

    internal static (string Root, string? Url) Defaults(string name) => name switch
    {
        "public" => ("storage/app/public", "/storage"),
        _ => ("storage/app/private", null),
    };

    IFilesystem Create(string name)
    {
        var section = config.GetSection($"filesystems:disks:{name}");
        var driver = section["driver"] ?? (name is "local" or "public" ? "local" : null)
            ?? throw new InvalidOperationException($"Disk '{name}' is not defined in config/Filesystems.cs.");

        if (driver == "local")
        {
            var (root, url) = Defaults(name);
            root = section["root"] ?? root;
            return new LocalFilesystem(Path.IsPathRooted(root) ? root : Path.Combine(env.ContentRootPath, root), section["url"] ?? url);
        }

        var package = driver switch
        {
            "s3" => "DotBlaze.Storage.S3",
            "azure" => "DotBlaze.Storage.Azure",
            "sftp" => "DotBlaze.Storage.Sftp",
            _ => throw new InvalidOperationException($"Unknown filesystem driver '{driver}' (options: local, s3, azure, sftp)."),
        };
        Assembly assembly;
        try { assembly = Assembly.Load(new AssemblyName(package)); }
        catch (FileNotFoundException) { throw new InvalidOperationException($"Disk '{name}' requires package {package}. Run: dotnet add package {package}"); }
        var type = assembly.GetTypes().Single(t => typeof(IFilesystemDriver).IsAssignableFrom(t) && !t.IsAbstract);
        return ((IFilesystemDriver)Activator.CreateInstance(type)!).Create(section, env.ContentRootPath);
    }
}

public class LocalFilesystem(string root, string? url = null) : IFilesystem
{
    readonly string root = Path.GetFullPath(root);

    public string Root => root;

    /// <summary>Absolute path; rejects paths that escape the root (e.g. "../../etc/passwd").</summary>
    public string PathOf(string path)
    {
        var full = Path.GetFullPath(Path.Combine(root, path.TrimStart('/', '\\')));
        if (full != root && !full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new UnauthorizedAccessException($"Path '{path}' is outside the disk.");
        return full;
    }

    public async Task Put(string path, Stream content)
    {
        var full = PathOf(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await using var file = File.Create(full);
        await content.CopyToAsync(file);
    }

    public Task<Stream> ReadStream(string path) => Task.FromResult<Stream>(File.OpenRead(PathOf(path)));
    public Task<bool> Exists(string path) => Task.FromResult(File.Exists(PathOf(path)));

    public Task Delete(string path)
    {
        File.Delete(PathOf(path));
        return Task.CompletedTask;
    }

    public Task<long> Size(string path) => Task.FromResult(new FileInfo(PathOf(path)).Length);

    public Task<IReadOnlyList<string>> Files(string directory = "")
    {
        var dir = PathOf(directory);
        IReadOnlyList<string> files = Directory.Exists(dir)
            ? Directory.GetFiles(dir).Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList()
            : [];
        return Task.FromResult(files);
    }

    public Task<IReadOnlyList<string>> Directories(string directory = "")
    {
        var dir = new DirectoryInfo(PathOf(directory));
        // Links are not followed: they can lead out of the disk or in circles.
        IReadOnlyList<string> directories = dir.Exists
            ? dir.GetDirectories().Where(d => d.LinkTarget is null).Select(d => Path.GetRelativePath(root, d.FullName).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList()
            : [];
        return Task.FromResult(directories);
    }

    public Task MakeDirectory(string directory)
    {
        Directory.CreateDirectory(PathOf(directory));
        return Task.CompletedTask;
    }

    public Task DeleteDirectory(string directory)
    {
        var dir = PathOf(directory).TrimEnd(Path.DirectorySeparatorChar);
        if (dir == root.TrimEnd(Path.DirectorySeparatorChar)) throw new ArgumentException("Refusing to delete the root of the disk.", nameof(directory));
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        return Task.CompletedTask;
    }

    public Task Copy(string from, string to) => Transfer(from, to, (source, target) => File.Copy(source, target, overwrite: true));
    public Task Move(string from, string to) => Transfer(from, to, (source, target) => File.Move(source, target, overwrite: true));

    Task Transfer(string from, string to, Action<string, string> action)
    {
        var (source, target) = (Existing(from), PathOf(to));
        if (source == target) return Task.CompletedTask;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        action(source, target);
        return Task.CompletedTask;
    }

    public Task<DateTimeOffset> LastModified(string path) => Task.FromResult(new DateTimeOffset(File.GetLastWriteTimeUtc(Existing(path)), TimeSpan.Zero));

    const UnixFileMode PublicMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    public Task<Visibility> GetVisibility(string path) => Task.FromResult(
        OperatingSystem.IsWindows() ? throw new NotSupportedException("Local disks have no visibility on Windows.")
        : File.GetUnixFileMode(Existing(path)).HasFlag(UnixFileMode.OtherRead) ? Visibility.Public : Visibility.Private);

    public Task SetVisibility(string path, Visibility visibility)
    {
        if (OperatingSystem.IsWindows()) throw new NotSupportedException("Local disks have no visibility on Windows.");
        File.SetUnixFileMode(Existing(path), visibility == Visibility.Public ? PublicMode : UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return Task.CompletedTask;
    }

    string Existing(string path) => File.Exists(PathOf(path)) ? PathOf(path) : throw new FileNotFoundException($"File '{path}' does not exist on the disk.", path);

    public string Url(string path) => url is null
        ? throw new InvalidOperationException("This disk has no url (private disk). Use the \"public\" disk or set \"url\" in config.")
        : $"{url.TrimEnd('/')}/{string.Join("/", path.TrimStart('/').Split('/').Select(Uri.EscapeDataString))}";

    public string TemporaryUrl(string path, TimeSpan expires) =>
        throw new NotSupportedException("TemporaryUrl is only supported by s3 and azure disks.");
}

public sealed class FakeFilesystem(string root) : LocalFilesystem(root, "/storage")
{
    public void AssertExists(string path)
    {
        if (!File.Exists(PathOf(path))) throw new InvalidOperationException($"File '{path}' does not exist on the fake disk.");
    }

    public void AssertMissing(string path)
    {
        if (File.Exists(PathOf(path))) throw new InvalidOperationException($"File '{path}' was not expected to exist.");
    }
}
