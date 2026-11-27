using System.Collections;

namespace DotBlaze.ArtificialIntelligence;

public sealed record ImageResponse : AiResult<IReadOnlyList<GeneratedImage>>
{
    public ImageResponse(AiResult<IReadOnlyList<GeneratedImage>> response) : base(response.Value, response.Provider, response.Model, response.Usage) { }
    public IReadOnlyList<GeneratedImage> Images => Value;
    public GeneratedImage FirstImage() => Images.First();
    public Task<string> Store(string? disk = null) => StoreAs(Guid.NewGuid().ToString("N")
        + (FirstImage().MediaType switch { "image/jpeg" => ".jpg", "image/webp" => ".webp", _ => ".png" }), disk);
    public async Task<string> StoreAs(string path, string? disk = null)
    {
        var bytes = FirstImage().Data ?? throw new NotSupportedException("This provider returned an image URL. Download it explicitly before storing it.");
        await Storage.Disk(disk).Put(path, bytes);
        return path;
    }
}

public sealed record AudioResponse : AiResult<byte[]>
{
    public AudioResponse(AiResult<byte[]> response, string format) : base(response.Value, response.Provider, response.Model, response.Usage) => Format = format;
    public byte[] Audio => Value;
    public string Format { get; }
    public Task<string> Store(string? disk = null) => StoreAs(Guid.NewGuid().ToString("N") + "." + Format, disk);
    public async Task<string> StoreAs(string path, string? disk = null)
    {
        await Storage.Disk(disk).Put(path, Audio);
        return path;
    }
}

public sealed record TranscriptionResponse : AiResult<string>
{
    public IReadOnlyList<TranscriptSegment> Segments { get; init; } = [];
    public TranscriptionResponse(AiResult<string> response) : base(response.Value, response.Provider, response.Model, response.Usage) { }
    public string Text => Value;
    public override string ToString() => Text;
}

public sealed record EmbeddingsResponse : AiResult<IReadOnlyList<float[]>>
{
    public EmbeddingsResponse(AiResult<IReadOnlyList<float[]>> response) : base(response.Value, response.Provider, response.Model, response.Usage) => Cached = response.Cached;
    public IReadOnlyList<float[]> Embeddings => Value;
}

public sealed record RerankingResponse : AiResult<IReadOnlyList<RankedDocument>>, IReadOnlyList<RankedDocument>
{
    public RerankingResponse(AiResult<IReadOnlyList<RankedDocument>> response) : base(response.Value, response.Provider, response.Model, response.Usage) { }
    public IReadOnlyList<RankedDocument> Results => Value;
    public int Count => Results.Count;
    public RankedDocument this[int index] => Results[index];
    public IEnumerator<RankedDocument> GetEnumerator() => Results.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
