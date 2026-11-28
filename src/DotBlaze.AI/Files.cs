using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;

namespace DotBlaze.ArtificialIntelligence;

public static class Files
{
    public static AiFake Fake() => AiFakes.Install("files");
    public static void AssertStored(Func<UploadAiFile, bool>? predicate = null) => AiFakes.AssertGenerated("files", predicate);
    public static void AssertNotStored(Func<UploadAiFile, bool>? predicate = null) => AiFakes.AssertNotGenerated("files", predicate);
    public static void AssertNothingStored() => AssertNotStored();
    public static void AssertDeleted(string id) => AiFakes.AssertGenerated<DeleteAiFile>("files", r => r.Id == id);
    public static void AssertNotDeleted(string id) => AiFakes.AssertNotGenerated<DeleteAiFile>("files", r => r.Id == id);

    public static class Document
    {
        public static PendingFile FromBytes(byte[] bytes, string filename) => new(BinarySource.FromBytes(bytes, filename));
        public static PendingFile FromString(string text, string filename = "document.txt") => FromBytes(Encoding.UTF8.GetBytes(text), filename);
        public static PendingFile FromPath(string path) => new(BinarySource.FromPath(path));
        public static PendingFile FromStorage(string path, string? disk = null) => new(BinarySource.FromStorage(path, disk));
        public static PendingFile FromUpload(IFormFile upload) => new(BinarySource.FromUpload(upload));
        public static FileReference FromId(string id) => new(id);
    }
}

internal sealed record BinarySource(string Filename, Func<CancellationToken, Task<byte[]>> Read)
{
    internal static BinarySource FromBytes(byte[] bytes, string filename)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(filename);
        return new(filename, token => { token.ThrowIfCancellationRequested(); return Task.FromResult(bytes); });
    }

    internal static BinarySource FromPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return new(Path.GetFileName(path), token => File.ReadAllBytesAsync(path, token));
    }

    internal static BinarySource FromStorage(string path, string? disk) =>
        new(Path.GetFileName(path), async token =>
        {
            token.ThrowIfCancellationRequested();
            await using var stream = await Storage.Disk(disk).ReadStream(path);
            return await ReadAll(stream, token);
        });

    internal static BinarySource FromUpload(IFormFile upload)
    {
        ArgumentNullException.ThrowIfNull(upload);
        return new(Path.GetFileName(upload.FileName), async token =>
        {
            await using var stream = upload.OpenReadStream();
            return await ReadAll(stream, token);
        });
    }

    static async Task<byte[]> ReadAll(Stream stream, CancellationToken token)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, token);
        return buffer.ToArray();
    }
}

public sealed class PendingFile
{
    readonly BinarySource source;
    string filename;
    string purpose = "assistants";
    IReadOnlyDictionary<string, object?> providerOptions = new Dictionary<string, object?>();
    internal PendingFile(BinarySource source) { this.source = source; filename = source.Filename; }
    public PendingFile As(string name) { filename = name; return this; }
    public PendingFile Purpose(string value) { purpose = value; return this; }
    public PendingFile WithProviderOptions(IReadOnlyDictionary<string, object?> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        providerOptions = new Dictionary<string, object?>(options);
        return this;
    }
    public async Task<DataContent> ToContent(string mediaType, CancellationToken cancellationToken = default) =>
        new(await source.Read(cancellationToken), mediaType) { Name = filename };
    public async Task<StoredFile> Put(string? provider = null, CancellationToken cancellationToken = default) =>
        new(await Ai.Generate(new UploadAiFile(await source.Read(cancellationToken), filename, purpose)
            { ProviderOptions = providerOptions }, new(provider), cancellationToken));
}

public sealed class FileReference(string id)
{
    public string Id { get; } = id;
    public HostedFileContent ToContent(string mediaType) => new(Id) { MediaType = mediaType };
    public async Task<StoredFile> Get(string? provider = null, CancellationToken cancellationToken = default) =>
        new(await Ai.Generate(new GetAiFile(Id), new(provider), cancellationToken));
    public async Task<byte[]> Download(string? provider = null, CancellationToken cancellationToken = default) =>
        (await Ai.Generate(new DownloadAiFile(Id), new(provider), cancellationToken)).Value;
    public async Task<bool> Delete(string? provider = null, CancellationToken cancellationToken = default) =>
        (await Ai.Generate(new DeleteAiFile(Id), new(provider), cancellationToken)).Value;
}

public sealed record StoredFile : AiResult<AiFile>
{
    public StoredFile(AiResult<AiFile> response) : base(response.Value, response.Provider, response.Model, response.Usage) { }
    public string Id => Value.Id;
    public string Filename => Value.Filename;
    public long Bytes => Value.Bytes;
    public string Purpose => Value.Purpose;
    public Task<bool> Delete(CancellationToken cancellationToken = default) => Files.Document.FromId(Id).Delete(Provider, cancellationToken);
    public Task<byte[]> Download(CancellationToken cancellationToken = default) => Files.Document.FromId(Id).Download(Provider, cancellationToken);
}
