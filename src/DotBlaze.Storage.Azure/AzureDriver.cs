using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Configuration;

namespace DotBlaze.Drivers;

/// <summary>
/// Azure Blob Storage disk ("azure"). Config keys: connection_string, or account and key; container, root,
/// url (public base URL), endpoint (the Azurite emulator or a sovereign cloud).
/// </summary>
public sealed class AzureDriver : IFilesystemDriver
{
    public IFilesystem Create(IConfigurationSection disk, string contentRoot)
    {
        string? Setting(string key) => disk[key] is { Length: > 0 } value ? value : null;
        var name = Setting("container") ?? throw new InvalidOperationException("Azure disk needs a \"container\".");
        BlobServiceClient service;
        if (Setting("connection_string") is { } connection) service = new BlobServiceClient(connection);
        else
        {
            if (Setting("account") is not { } account || Setting("key") is not { } key)
                throw new InvalidOperationException("Azure disk needs a \"connection_string\", or an \"account\" and a \"key\".");
            service = new BlobServiceClient(new Uri(Setting("endpoint") ?? $"https://{account}.blob.core.windows.net"), new Azure.Storage.StorageSharedKeyCredential(account, key));
        }
        return new AzureFilesystem(service.GetBlobContainerClient(name), Setting("root")?.Trim('/'), Setting("url"));
    }
}

public sealed class AzureFilesystem(BlobContainerClient container, string? root, string? url) : IFilesystem
{
    static readonly FileExtensionContentTypeProvider Types = new();

    // A URL drops ".." with the part before it, which could name a blob outside the root or in another container.
    string Key(string path) => path.Split('/', '\\').Any(part => part is "." or "..") ? throw new UnauthorizedAccessException($"Path '{path}' is outside the disk.")
        : string.IsNullOrEmpty(root) ? path.TrimStart('/') : $"{root}/{path.TrimStart('/')}";
    string Relative(string key) => string.IsNullOrEmpty(root) ? key : key[(root.Length + 1)..];
    BlobClient Blob(string path) => container.GetBlobClient(Key(path));

    public Task Put(string path, Stream content) => Blob(path).UploadAsync(content, new BlobUploadOptions
    {
        HttpHeaders = new BlobHttpHeaders { ContentType = Types.TryGetContentType(path, out var type) ? type : "application/octet-stream" },
    });

    public Task<Stream> ReadStream(string path) => Blob(path).OpenReadAsync();
    public async Task<bool> Exists(string path) => await Blob(path).ExistsAsync();
    public Task Delete(string path) => Blob(path).DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots);
    async Task<BlobProperties> Properties(string path) => await Blob(path).GetPropertiesAsync();
    public async Task<long> Size(string path) => (await Properties(path)).ContentLength;
    public async Task<DateTimeOffset> LastModified(string path) => (await Properties(path)).LastModified;
    public async Task<string> MimeType(string path) => (await Properties(path)).ContentType;

    string? Prefix(string directory) => Key(directory).TrimEnd('/') is { Length: > 0 } prefix ? prefix + "/" : null;

    async Task<List<BlobHierarchyItem>> Level(string directory)
    {
        var items = new List<BlobHierarchyItem>();
        await foreach (var item in container.GetBlobsByHierarchyAsync(new GetBlobsByHierarchyOptions { Delimiter = "/", Prefix = Prefix(directory) })) items.Add(item);
        return items;
    }

    public async Task<IReadOnlyList<string>> Files(string directory = "") => [.. (await Level(directory)).Where(i => i.IsBlob).Select(i => Relative(i.Blob.Name))];
    public async Task<IReadOnlyList<string>> Directories(string directory = "") => [.. (await Level(directory)).Where(i => i.IsPrefix).Select(i => Relative(i.Prefix).TrimEnd('/'))];

    public async Task<IReadOnlyList<string>> AllFiles(string directory = "")
    {
        var files = new List<string>();
        await foreach (var blob in container.GetBlobsAsync(new GetBlobsOptions { Prefix = Prefix(directory) })) files.Add(Relative(blob.Name));
        return files;
    }

    /// <summary>Does nothing: directories only exist as part of blob names.</summary>
    public Task MakeDirectory(string directory) => Task.CompletedTask;

    public async Task DeleteDirectory(string directory)
    {
        if (directory.Trim('/').Length == 0) throw new ArgumentException("Refusing to delete the root of the disk.", nameof(directory));
        foreach (var file in await AllFiles(directory)) await Delete(file);
    }

    public async Task Copy(string from, string to)
    {
        if (Key(from) == Key(to)) return;
        var target = Blob(to);
        var operation = await target.StartCopyFromUriAsync(Blob(from).Uri);
        await operation.WaitForCompletionAsync();
        BlobProperties copied = await target.GetPropertiesAsync();
        if (copied.CopyStatus != CopyStatus.Success) throw new RequestFailedException($"Azure could not copy '{from}': {copied.CopyStatusDescription}");
    }

    public Task<Visibility> GetVisibility(string path) => throw NoVisibility();
    public Task SetVisibility(string path, Visibility visibility) => throw NoVisibility();
    static NotSupportedException NoVisibility() => new("Azure sets public access per container, not per file. Use a private container and TemporaryUrl().");

    public string Url(string path) => string.IsNullOrEmpty(url) ? Blob(path).Uri.AbsoluteUri
        : $"{url.TrimEnd('/')}/{string.Join("/", Key(path).Split('/').Select(Uri.EscapeDataString))}";

    public string TemporaryUrl(string path, TimeSpan expires)
    {
        var blob = Blob(path);
        if (!blob.CanGenerateSasUri) throw new InvalidOperationException("Temporary URLs need the account key: use \"account\" and \"key\", or a connection string with AccountKey.");
        return blob.GenerateSasUri(BlobSasPermissions.Read, Date.UtcNow.Add(expires)).AbsoluteUri;
    }
}
