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
}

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

        var package = driver == "s3" ? "DotBlaze.Storage.S3"
            : throw new InvalidOperationException($"Unknown filesystem driver '{driver}' (options: local, s3).");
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

    public string Url(string path) => url is null
        ? throw new InvalidOperationException("This disk has no url (private disk). Use the \"public\" disk or set \"url\" in config.")
        : $"{url.TrimEnd('/')}/{string.Join("/", path.TrimStart('/').Split('/').Select(Uri.EscapeDataString))}";

    public string TemporaryUrl(string path, TimeSpan expires) =>
        throw new NotSupportedException("TemporaryUrl is only supported by the s3 disk.");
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
