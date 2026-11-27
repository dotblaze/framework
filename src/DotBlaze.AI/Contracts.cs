using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace DotBlaze.ArtificialIntelligence;

/// <summary>Provider names and optional model overrides, tried in order on transient failures.</summary>
public sealed record AiOptions(string? Provider = null, string? Model = null, IReadOnlyList<AiProviderChoice>? Failover = null)
{
    internal static AiOptions Resolve(AiOptions? options, string? provider, string? model) =>
        (options ?? new()) with { Provider = provider ?? options?.Provider, Model = model ?? options?.Model };
}
public sealed record AiProviderChoice(string Provider, string? Model = null);

public interface IAi
{
    /// <summary>Returns a caller-owned client. Tools are invoked by <see cref="Agent"/>.</summary>
    IChatClient Chat(AiOptions? options = null);
    Task<AiResult<T>> Generate<T>(AiRequest<T> request, AiOptions? options = null, CancellationToken cancellationToken = default);
}

/// <summary>Implement for additional media/retrieval providers; register as a keyed service using the provider name.</summary>
public interface IAiGenerator
{
    Task<AiResult<T>> Generate<T>(AiRequest<T> request, string? model, CancellationToken cancellationToken);
}

/// <summary>A configurable chat driver. Register as a keyed service using the driver name.</summary>
public interface IAiGateway
{
    /// <summary>Create a caller-owned client for one named provider. The agent owns tool execution and conversation storage.</summary>
    IChatClient CreateChatClient(string provider, IConfigurationSection configuration, string? model = null);
}

public record AiResult<T>(T Value, string Provider, string? Model = null, UsageDetails? Usage = null);
public sealed record AiUsageRecorded(string Provider, string Operation, string? Model, UsageDetails? Usage, TimeSpan Duration);

public abstract record AiRequest
{
    public abstract string Operation { get; }
    public abstract void Validate();
    protected static void Required(string value, string name) => ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
}

public abstract record AiRequest<T> : AiRequest;

public sealed record GenerateImages(string Prompt, int Count = 1, string Size = "1024x1024", string? Quality = null) : AiRequest<IReadOnlyList<GeneratedImage>>
{
    public override string Operation => "images";
    public override void Validate()
    {
        Required(Prompt, nameof(Prompt));
        Required(Size, nameof(Size));
        ArgumentOutOfRangeException.ThrowIfLessThan(Count, 1);
        if (Quality is not (null or "auto" or "low" or "medium" or "high"))
            throw new ArgumentException("Image quality must be auto, low, medium, or high.", nameof(Quality));
    }
}

public sealed record GeneratedImage(byte[]? Data = null, string? Url = null);

public sealed record GenerateSpeech(string Text, string Voice = "alloy", string Format = "mp3", string? Instructions = null) : AiRequest<byte[]>
{
    public override string Operation => "audio";
    public override void Validate()
    {
        Required(Text, nameof(Text));
        Required(Voice, nameof(Voice));
        if (Format is not ("mp3" or "opus" or "aac" or "flac" or "wav" or "pcm"))
            throw new ArgumentException("Unsupported speech format.", nameof(Format));
    }
}

public sealed record TranscribeAudio(byte[] Data, string Filename, string? Language = null) : AiRequest<string>
{
    public override string Operation => "transcription";
    public override void Validate()
    {
        ArgumentNullException.ThrowIfNull(Data);
        ArgumentOutOfRangeException.ThrowIfZero(Data.Length);
        Required(Filename, nameof(Filename));
    }
}

public sealed record GenerateEmbeddings(IReadOnlyList<string> Inputs, int? Dimensions = null) : AiRequest<IReadOnlyList<float[]>>
{
    public override string Operation => "embeddings";
    public override void Validate()
    {
        ArgumentNullException.ThrowIfNull(Inputs);
        ArgumentOutOfRangeException.ThrowIfZero(Inputs.Count);
        foreach (var input in Inputs) Required(input, nameof(Inputs));
        if (Dimensions is { } dimensions) ArgumentOutOfRangeException.ThrowIfLessThan(dimensions, 1);
    }
}

public sealed record RerankDocuments(string Query, IReadOnlyList<string> Documents, int? Top = null) : AiRequest<IReadOnlyList<RankedDocument>>
{
    public override string Operation => "reranking";
    public override void Validate()
    {
        Required(Query, nameof(Query));
        ArgumentNullException.ThrowIfNull(Documents);
        ArgumentOutOfRangeException.ThrowIfZero(Documents.Count);
        foreach (var document in Documents) Required(document, nameof(Documents));
        if (Top is { } top) ArgumentOutOfRangeException.ThrowIfLessThan(top, 1);
    }
}

public sealed record RankedDocument(int Index, string Document, double Score);

public sealed record UploadAiFile(byte[] Data, string Filename, string Purpose = "assistants") : AiRequest<AiFile>
{
    public override string Operation => "files";
    public override void Validate()
    {
        ArgumentNullException.ThrowIfNull(Data);
        ArgumentOutOfRangeException.ThrowIfZero(Data.Length);
        Required(Filename, nameof(Filename));
        Required(Purpose, nameof(Purpose));
    }
}

public sealed record GetAiFile(string Id) : AiRequest<AiFile>
{
    public override string Operation => "files";
    public override void Validate() => Required(Id, nameof(Id));
}

public sealed record DownloadAiFile(string Id) : AiRequest<byte[]>
{
    public override string Operation => "files";
    public override void Validate() => Required(Id, nameof(Id));
}

public sealed record DeleteAiFile(string Id) : AiRequest<bool>
{
    public override string Operation => "files";
    public override void Validate() => Required(Id, nameof(Id));
}

public sealed record AiFile(string Id, string Filename, long Bytes, string Purpose);

public sealed record CreateVectorStore(string Name, IReadOnlyList<string>? FileIds = null) : AiRequest<AiVectorStore>
{
    public override string Operation => "vector_stores";
    public override void Validate()
    {
        Required(Name, nameof(Name));
        foreach (var id in FileIds ?? []) Required(id, nameof(FileIds));
    }
}

public sealed record GetVectorStore(string Id) : AiRequest<AiVectorStore>
{
    public override string Operation => "vector_stores";
    public override void Validate() => Required(Id, nameof(Id));
}

public sealed record DeleteVectorStore(string Id) : AiRequest<bool>
{
    public override string Operation => "vector_stores";
    public override void Validate() => Required(Id, nameof(Id));
}

public sealed record AddVectorStoreFile(string StoreId, string FileId) : AiRequest<VectorStoreFile>
{
    public override string Operation => "vector_stores";
    public override void Validate() { Required(StoreId, nameof(StoreId)); Required(FileId, nameof(FileId)); }
}

public sealed record RemoveVectorStoreFile(string StoreId, string FileId) : AiRequest<bool>
{
    public override string Operation => "vector_stores";
    public override void Validate() { Required(StoreId, nameof(StoreId)); Required(FileId, nameof(FileId)); }
}

public sealed record SearchVectorStore(string StoreId, string Query, int Limit = 10) : AiRequest<IReadOnlyList<VectorSearchResult>>
{
    public override string Operation => "vector_stores";
    public override void Validate()
    {
        Required(StoreId, nameof(StoreId));
        Required(Query, nameof(Query));
        if (Limit is < 1 or > 50) throw new ArgumentOutOfRangeException(nameof(Limit));
    }
}

public sealed record AiVectorStore(string Id, string Name, string Status);
public sealed record VectorStoreFile(string Id, string Status);
public sealed record VectorSearchResult(string FileId, string Filename, double Score, string Text);
