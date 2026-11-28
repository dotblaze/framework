using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace DotBlaze.ArtificialIntelligence;

/// <summary>Provider names and optional model overrides, tried in order on transient failures.</summary>
public sealed record AiOptions(string? Provider = null, string? Model = null, IReadOnlyList<AiProviderChoice>? Failover = null)
{
    /// <summary>For text requests without an explicit model: use the provider's <c>models:cheapest</c> or <c>models:smartest</c>.</summary>
    public AiModelTier Tier { get; init; }

    internal static AiOptions Resolve(AiOptions? options, string? provider, string? model) =>
        (options ?? new()) with { Provider = provider ?? options?.Provider, Model = model ?? options?.Model };
}
public sealed record AiProviderChoice(string Provider, string? Model = null);

/// <summary>Well-known <see cref="ChatOptions.AdditionalProperties"/> keys understood by the built-in gateways.</summary>
public static class AiChatOptions
{
    /// <summary>true: ask the provider to cache the stable request prefix (Anthropic <c>cache_control</c>).</summary>
    public const string CachePrompt = "dotblaze.cache_prompt";
    /// <summary>Anthropic cache lifetime: "5m" (default) or "1h".</summary>
    public const string CacheTtl = "dotblaze.cache_ttl";
}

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

public record AiResult<T>(T Value, string Provider, string? Model = null, UsageDetails? Usage = null)
{
    public bool Cached { get; init; }
}
public sealed record AiUsageRecorded(string Provider, string Operation, string? Model, UsageDetails? Usage, TimeSpan Duration)
{
    /// <summary>Estimated cost from <c>ai:providers:{provider}:pricing:{model}</c>; null when no price is configured.</summary>
    public decimal? Cost { get; init; }
}

/// <summary>Token prices per million tokens, in the currency you configure.</summary>
public sealed record AiPrice(decimal Input, decimal Output, decimal? CachedInput = null)
{
    public decimal Estimate(UsageDetails usage)
    {
        var cached = usage.CachedInputTokenCount ?? 0;
        var input = Math.Max(0, (usage.InputTokenCount ?? 0) - cached);
        return (input * Input + cached * (CachedInput ?? Input) + (usage.OutputTokenCount ?? 0) * Output) / 1_000_000m;
    }

    internal static AiPrice? From(IConfigurationSection provider, string? model)
    {
        if (model is null) return null;
        var section = provider.GetSection("pricing").GetChildren().FirstOrDefault(c => string.Equals(c.Key, model, StringComparison.OrdinalIgnoreCase));
        if (section is null) return null;
        decimal? Read(string key) => decimal.TryParse(section[key], System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out var value) && value >= 0 ? value : null;
        return Read("input") is { } input && Read("output") is { } output ? new(input, output, Read("cached_input")) : null;
    }
}

public abstract record AiRequest
{
    public abstract string Operation { get; }
    public abstract void Validate();
    protected static void Required(string value, string name) => ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
}

public abstract record AiRequest<T> : AiRequest;

public sealed record GenerateImages(string Prompt, int Count = 1, string Size = "1024x1024", string? Quality = null) : AiRequest<IReadOnlyList<GeneratedImage>>
{
    public IReadOnlyList<DataContent> Attachments { get; init; } = [];
    public override string Operation => "images";
    public override void Validate()
    {
        Required(Prompt, nameof(Prompt));
        Required(Size, nameof(Size));
        ArgumentOutOfRangeException.ThrowIfLessThan(Count, 1);
        if (Quality is not (null or "auto" or "low" or "medium" or "high"))
            throw new ArgumentException("Image quality must be auto, low, medium, or high.", nameof(Quality));
        foreach (var image in Attachments)
            if (image is null || image.Data.IsEmpty || image.MediaType is not ("image/png" or "image/jpeg" or "image/webp"))
                throw new ArgumentException("Reference images must contain PNG, JPEG, or WebP data.", nameof(Attachments));
    }
}

public sealed record GeneratedImage(byte[]? Data = null, string? Url = null)
{
    public string MediaType { get; init; } = "image/png";
}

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

public sealed record TranscribeSpeakers(byte[] Data, string Filename, string? Language = null) : AiRequest<DiarizedTranscript>
{
    public override string Operation => "transcription";
    public override void Validate() => new TranscribeAudio(Data, Filename, Language).Validate();
}

public sealed record TranscriptSegment(string Speaker, string Text, double Start, double End);
public sealed record DiarizedTranscript(string Text, IReadOnlyList<TranscriptSegment> Segments);

public sealed record GenerateEmbeddings(IReadOnlyList<string> Inputs, int? Dimensions = null) : AiRequest<IReadOnlyList<float[]>>
{
    /// <summary>Each group produces one vector. Use either text Inputs or ContentInputs.</summary>
    public IReadOnlyList<IReadOnlyList<AIContent>>? ContentInputs { get; init; }
    public TimeSpan? CacheDuration { get; init; }
    public string? CacheStore { get; init; }
    public int InputCount => ContentInputs?.Count ?? Inputs.Count;
    public override string Operation => "embeddings";
    public override void Validate()
    {
        ArgumentNullException.ThrowIfNull(Inputs);
        ArgumentOutOfRangeException.ThrowIfZero(InputCount);
        if (ContentInputs is not null)
        {
            if (Inputs.Count > 0) throw new ArgumentException("Use either text inputs or content inputs.");
            foreach (var parts in ContentInputs)
            {
                if (parts is null || parts.Count == 0) throw new ArgumentException("Embedding content cannot be empty.");
                foreach (var part in parts)
                {
                    if (part is TextContent text) Required(text.Text, nameof(ContentInputs));
                    else if (part is DataContent data && !data.Data.IsEmpty) Required(data.MediaType, nameof(ContentInputs));
                    else if (part is UriContent uri) Required(uri.MediaType, nameof(ContentInputs));
                    else throw new ArgumentException("Embedding content must be text, inline data, or a media URI.");
                }
            }
        }
        foreach (var input in Inputs) Required(input, nameof(Inputs));
        if (Dimensions is { } dimensions) ArgumentOutOfRangeException.ThrowIfLessThan(dimensions, 1);
        if (CacheDuration is { } ttl && ttl <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(CacheDuration));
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
    public IReadOnlyDictionary<string, object?> ProviderOptions { get; init; } = new Dictionary<string, object?>();
    public override string Operation => "files";
    public override void Validate()
    {
        ArgumentNullException.ThrowIfNull(Data);
        ArgumentOutOfRangeException.ThrowIfZero(Data.Length);
        Required(Filename, nameof(Filename));
        Required(Purpose, nameof(Purpose));
        ArgumentNullException.ThrowIfNull(ProviderOptions);
        foreach (var key in ProviderOptions.Keys)
        {
            Required(key, nameof(ProviderOptions));
            var field = key.Split('[')[0];
            if (field.Equals("file", StringComparison.OrdinalIgnoreCase) || field.Equals("filename", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Use the document source and As(filename) to set the uploaded file.", nameof(ProviderOptions));
        }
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
    public IReadOnlyDictionary<string, object>? Attributes { get; init; }
    public override string Operation => "vector_stores";
    public override void Validate()
    {
        Required(StoreId, nameof(StoreId)); Required(FileId, nameof(FileId));
        if (Attributes?.Count > 16) throw new ArgumentException("Vector store files support at most 16 attributes.");
        foreach (var (key, value) in Attributes ?? new Dictionary<string, object>())
        {
            Required(key, nameof(Attributes));
            if (key.Length > 64) throw new ArgumentException("Attribute keys cannot exceed 64 characters.");
            VectorSearchFilter.ValidateValue(value);
        }
    }
}

public sealed record RemoveVectorStoreFile(string StoreId, string FileId) : AiRequest<bool>
{
    public override string Operation => "vector_stores";
    public override void Validate() { Required(StoreId, nameof(StoreId)); Required(FileId, nameof(FileId)); }
}

public sealed record SearchVectorStore(string StoreId, string Query, int Limit = 10) : AiRequest<IReadOnlyList<VectorSearchResult>>
{
    public VectorSearchFilter? Filter { get; init; }
    public override string Operation => "vector_stores";
    public override void Validate()
    {
        Required(StoreId, nameof(StoreId));
        Required(Query, nameof(Query));
        if (Limit is < 1 or > 50) throw new ArgumentOutOfRangeException(nameof(Limit));
        Filter?.Validate();
    }
}

public sealed record AiVectorStore(string Id, string Name, string Status);
public sealed record VectorStoreFile(string Id, string Status);
public sealed record VectorSearchResult(string FileId, string Filename, double Score, string Text);

public sealed record VectorSearchFilter(string Key, object Value, string Operator = "eq")
{
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Key);
        if (Operator is not ("eq" or "ne" or "gt" or "gte" or "lt" or "lte"))
            throw new ArgumentException("Filter operator must be eq, ne, gt, gte, lt, or lte.");
        ValidateValue(Value);
    }
    internal static void ValidateValue(object? value)
    {
        var json = System.Text.Json.JsonSerializer.SerializeToElement(value);
        if (json.ValueKind is not (System.Text.Json.JsonValueKind.String or System.Text.Json.JsonValueKind.Number
            or System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False)
            || (json.ValueKind == System.Text.Json.JsonValueKind.String && json.GetString()!.Length > 512))
            throw new ArgumentException("Metadata values must be numbers, booleans, or strings up to 512 characters.");
    }
    public object ToProviderFilter()
    {
        Validate();
        return new { type = Operator, key = Key, value = Value };
    }
}
