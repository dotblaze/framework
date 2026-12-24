using System.Text;
using Microsoft.Extensions.Configuration;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Messages.Transport;
using Renci.SshNet.Sftp;

namespace DotBlaze.Drivers;

/// <summary>
/// SFTP disk ("sftp"). Config keys: host, port, username, password, private_key (the key itself or a path to it), passphrase,
/// host_fingerprint, root, url (public base URL), timeout (seconds).
/// </summary>
public sealed class SftpDriver : IFilesystemDriver
{
    public IFilesystem Create(IConfigurationSection disk, string contentRoot)
    {
        string? Setting(string key) => disk[key] is { Length: > 0 } value ? value : null;
        string Required(string key) => Setting(key) ?? throw new InvalidOperationException($"SFTP disk needs a \"{key}\".");

        var user = Required("username");
        var methods = new List<AuthenticationMethod>();
        if (Setting("private_key") is { } key)
        {
            using var stream = key.Contains("-----BEGIN", StringComparison.Ordinal)
                ? new MemoryStream(Encoding.UTF8.GetBytes(key.ReplaceLineEndings("\n")))
                : (Stream)File.OpenRead(Path.IsPathRooted(key) ? key : Path.Combine(contentRoot, key));
            methods.Add(new PrivateKeyAuthenticationMethod(user, new PrivateKeyFile(stream, Setting("passphrase"))));
        }
        if (Setting("password") is { } password) methods.Add(new PasswordAuthenticationMethod(user, password));
        if (methods.Count == 0) throw new InvalidOperationException("SFTP disk needs a \"password\" or a \"private_key\".");

        var connection = new ConnectionInfo(Required("host"), int.Parse(Setting("port") ?? "22"), user, [.. methods])
        {
            Timeout = TimeSpan.FromSeconds(int.Parse(Setting("timeout") ?? "30")),
        };
        return new SftpFilesystem(connection, Setting("host_fingerprint"), Setting("root") ?? "", Setting("url"));
    }
}

/// <summary>Files on an SSH server, over one connection that is opened on first use and again when it was lost.</summary>
public sealed class SftpFilesystem(ConnectionInfo connection, string? hostFingerprint, string root, string? url) : IFilesystem, IDisposable
{
    readonly SemaphoreSlim connecting = new(1);
    SftpClient? client;

    async Task<SftpClient> Client()
    {
        if (client is { IsConnected: true } open) return open;
        await connecting.WaitAsync();
        try
        {
            if (client is { IsConnected: true } other) return other;
            client?.Dispose();
            var fresh = new SftpClient(connection) { KeepAliveInterval = TimeSpan.FromSeconds(30), OperationTimeout = connection.Timeout };
            string? unexpected = null;
            if (hostFingerprint is not null) fresh.HostKeyReceived += (_, e) =>
            {
                // "SHA256:..." as ssh-keygen -l prints it, with or without the prefix.
                var expected = hostFingerprint.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase) ? hostFingerprint[7..] : hostFingerprint;
                e.CanTrust = string.Equals(expected.Trim().TrimEnd('='), e.FingerPrintSHA256.TrimEnd('='), StringComparison.Ordinal);
                if (!e.CanTrust) unexpected = e.FingerPrintSHA256;
            };
            try { await fresh.ConnectAsync(CancellationToken.None); }
            catch (Exception e)
            {
                fresh.Dispose();
                if (unexpected is not null) throw new SshConnectionException($"The SSH server {connection.Host} has the key SHA256:{unexpected}, not the one in \"host_fingerprint\".", DisconnectReason.HostKeyNotVerifiable, e);
                throw;
            }
            return client = fresh;
        }
        finally { connecting.Release(); }
    }

    /// <summary>The path on the server; rejects paths that leave the root.</summary>
    string PathOf(string path)
    {
        var parts = new List<string>();
        foreach (var part in path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part != "..") parts.Add(part);
            else if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
            else throw new UnauthorizedAccessException($"Path '{path}' is outside the disk.");
        }
        var relative = string.Join("/", parts);
        var start = root.TrimEnd('/');
        return start.Length > 0 ? relative.Length > 0 ? $"{start}/{relative}" : start
            : root.Length > 0 ? "/" + relative : relative.Length > 0 ? relative : ".";
    }

    static string Clean(string path) => path.Trim('/');

    static async Task CreateDirectories(SftpClient sftp, string directory)
    {
        if (directory is "" or "." or "/" || await sftp.ExistsAsync(directory)) return;
        await CreateDirectories(sftp, Parent(directory));
        try { await sftp.CreateDirectoryAsync(directory); }
        catch (SshException) when (sftp.Exists(directory)) { }   // made by someone else in the meantime
    }

    static string Parent(string path) => path.LastIndexOf('/') switch { < 0 => "", 0 => "/", var i => path[..i] };

    public async Task Put(string path, Stream content)
    {
        var (sftp, target) = (await Client(), PathOf(path));
        await CreateDirectories(sftp, Parent(target));
        await using var file = await sftp.OpenAsync(target, FileMode.Create, FileAccess.Write, CancellationToken.None);
        await content.CopyToAsync(file);
    }

    public async Task<Stream> ReadStream(string path) => await (await Client()).OpenAsync(PathOf(path), FileMode.Open, FileAccess.Read, CancellationToken.None);

    async Task<SftpFileAttributes> Attributes(string path) => await (await Client()).GetAttributesAsync(PathOf(path), CancellationToken.None);

    public async Task<bool> Exists(string path)
    {
        try { return (await Attributes(path)).IsRegularFile; }
        catch (SftpPathNotFoundException) { return false; }
    }

    public async Task Delete(string path)
    {
        try { await (await Client()).DeleteFileAsync(PathOf(path), CancellationToken.None); }
        catch (SftpPathNotFoundException) { }   // like the other disks
    }

    public async Task<long> Size(string path) => (await Attributes(path)).Size;
    public async Task<DateTimeOffset> LastModified(string path) => new(DateTime.SpecifyKind((await Attributes(path)).LastWriteTimeUtc, DateTimeKind.Utc));

    async Task<List<ISftpFile>> List(string directory)
    {
        var files = new List<ISftpFile>();
        try
        {
            await foreach (var file in (await Client()).ListDirectoryAsync(PathOf(directory), CancellationToken.None))
                if (file.Name is not ("." or "..")) files.Add(file);
        }
        catch (SftpPathNotFoundException) { }
        files.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return files;
    }

    static string Child(string directory, ISftpFile file) => Clean(directory) is { Length: > 0 } parent ? $"{parent}/{file.Name}" : file.Name;

    public async Task<IReadOnlyList<string>> Files(string directory = "") => [.. (await List(directory)).Where(f => f.IsRegularFile).Select(f => Child(directory, f))];
    // Links are not followed: they can lead out of the disk or in circles.
    public async Task<IReadOnlyList<string>> Directories(string directory = "") => [.. (await List(directory)).Where(f => f.IsDirectory).Select(f => Child(directory, f))];

    public async Task MakeDirectory(string directory) => await CreateDirectories(await Client(), PathOf(directory));

    public async Task DeleteDirectory(string directory)
    {
        if (PathOf(directory) == PathOf("")) throw new ArgumentException("Refusing to delete the root of the disk.", nameof(directory));
        var sftp = await Client();
        if (!await sftp.ExistsAsync(PathOf(directory))) return;
        foreach (var file in await List(directory))
            if (file.IsDirectory) await DeleteDirectory(Child(directory, file));
            else await sftp.DeleteFileAsync(file.FullName, CancellationToken.None);
        await sftp.DeleteDirectoryAsync(PathOf(directory), CancellationToken.None);
    }

    public async Task Move(string from, string to)
    {
        var (sftp, source, target) = (await Client(), PathOf(from), PathOf(to));
        if (source == target) return;
        await sftp.GetAttributesAsync(source, CancellationToken.None);   // a missing file fails before anything changes
        await CreateDirectories(sftp, Parent(target));
        try { sftp.RenameFile(source, target, isPosix: true); }   // replaces the target in one step
        catch (NotSupportedException)
        {
            await Delete(to);
            await sftp.RenameFileAsync(source, target, CancellationToken.None);
        }
    }

    public async Task<Visibility> GetVisibility(string path) => (await Attributes(path)).OthersCanRead ? Visibility.Public : Visibility.Private;
    public async Task SetVisibility(string path, Visibility visibility) =>
        (await Client()).ChangePermissions(PathOf(path), visibility == Visibility.Public ? (short)644 : (short)600);

    public string Url(string path) => string.IsNullOrEmpty(url)
        ? throw new InvalidOperationException("This SFTP disk has no \"url\" in config.")
        : $"{url.TrimEnd('/')}/{string.Join("/", path.TrimStart('/').Split('/').Select(Uri.EscapeDataString))}";

    public string TemporaryUrl(string path, TimeSpan expires) => throw new NotSupportedException("An SFTP server has no temporary URLs. Return Storage.Download() from a signed route instead.");

    public void Dispose() { client?.Dispose(); connecting.Dispose(); }
}
