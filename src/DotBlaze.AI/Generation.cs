using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;

namespace DotBlaze.ArtificialIntelligence;

public abstract class PendingGeneration<TSelf> where TSelf : PendingGeneration<TSelf>
{
    TimeSpan? timeout;

    public TSelf Timeout(int seconds)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(seconds, 1);
        timeout = TimeSpan.FromSeconds(seconds);
        return (TSelf)this;
    }

    protected async Task<T> Run<T>(Func<CancellationToken, Task<T>> generate, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (timeout is null) return await generate(cancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout.Value);
        return await generate(deadline.Token);
    }
}

public static class Image
{
    public static PendingImage Of(string prompt) => new(prompt);
    public static AiFake Fake(params byte[][] responses)
    {
        var fake = AiFakes.Install("images");
        foreach (var bytes in responses) fake.Respond<IReadOnlyList<GeneratedImage>>([new(bytes)]);
        return fake;
    }
    public static void AssertGenerated(Func<GenerateImages, bool>? predicate = null) => AiFakes.AssertGenerated("images", predicate);
    public static void AssertNotGenerated(Func<GenerateImages, bool>? predicate = null) => AiFakes.AssertNotGenerated("images", predicate);
    public static void AssertNothingGenerated() => AssertNotGenerated();
}

public sealed class PendingImage(string prompt) : PendingGeneration<PendingImage>
{
    GenerateImages request = new(prompt);
    public PendingImage Square() => Size("1024x1024");
    public PendingImage Portrait() => Size("1024x1536");
    public PendingImage Landscape() => Size("1536x1024");
    public PendingImage Size(string size) { request = request with { Size = size }; return this; }
    public PendingImage Quality(string quality) { request = request with { Quality = quality }; return this; }
    public PendingImage Count(int count) { request = request with { Count = count }; return this; }
    public PendingImage Attachments(params DataContent[] images) { request = request with { Attachments = [.. images] }; return this; }

    public Task<ImageResponse> Generate(string? provider = null, string? model = null, CancellationToken cancellationToken = default) =>
        Generate(new AiOptions(provider, model), cancellationToken);
    public Task<ImageResponse> Generate(AiOptions options, CancellationToken cancellationToken = default) =>
        Run(async token => new ImageResponse(await Ai.Generate(request, options, token)), cancellationToken);
}

public static class Audio
{
    public static PendingAudio Of(string text) => new(text);
    public static AiFake Fake(params byte[][] responses)
    {
        var fake = AiFakes.Install("audio");
        foreach (var bytes in responses) fake.Respond<byte[]>(bytes);
        return fake;
    }
    public static void AssertGenerated(Func<GenerateSpeech, bool>? predicate = null) => AiFakes.AssertGenerated("audio", predicate);
    public static void AssertNotGenerated(Func<GenerateSpeech, bool>? predicate = null) => AiFakes.AssertNotGenerated("audio", predicate);
    public static void AssertNothingGenerated() => AssertNotGenerated();
}

public sealed class PendingAudio(string text) : PendingGeneration<PendingAudio>
{
    GenerateSpeech request = new(text);
    public PendingAudio Voice(string voice) { request = request with { Voice = voice }; return this; }
    public PendingAudio Format(string format) { request = request with { Format = format }; return this; }
    public PendingAudio Instructions(string instructions) { request = request with { Instructions = instructions }; return this; }

    public Task<AudioResponse> Generate(string? provider = null, string? model = null, CancellationToken cancellationToken = default) =>
        Generate(new AiOptions(provider, model), cancellationToken);
    public Task<AudioResponse> Generate(AiOptions options, CancellationToken cancellationToken = default) =>
        Run(async token => new AudioResponse(await Ai.Generate(request, options, token), request.Format), cancellationToken);
}

public static class Transcription
{
    public static PendingTranscription FromBytes(byte[] bytes, string filename) => new(BinarySource.FromBytes(bytes, filename));
    public static PendingTranscription FromPath(string path) => new(BinarySource.FromPath(path));
    public static PendingTranscription FromStorage(string path, string? disk = null) => new(BinarySource.FromStorage(path, disk));
    public static PendingTranscription FromUpload(IFormFile upload) => new(BinarySource.FromUpload(upload));
    public static AiFake Fake(params string[] responses)
    {
        var fake = AiFakes.Install("transcription");
        foreach (var text in responses) fake.Respond<string>(text);
        return fake;
    }
    public static void AssertGenerated(Func<TranscribeAudio, bool>? predicate = null) => AiFakes.AssertGenerated("transcription", predicate);
    public static void AssertNotGenerated(Func<TranscribeAudio, bool>? predicate = null) => AiFakes.AssertNotGenerated("transcription", predicate);
    public static void AssertNothingGenerated() => AssertNotGenerated();
}

public sealed class PendingTranscription : PendingGeneration<PendingTranscription>
{
    readonly BinarySource source;
    string? language;
    bool diarize;
    internal PendingTranscription(BinarySource source) => this.source = source;
    public PendingTranscription Language(string value) { language = value; return this; }
    public PendingTranscription Diarize() { diarize = true; return this; }
    public Task<TranscriptionResponse> Generate(string? provider = null, string? model = null, CancellationToken cancellationToken = default) =>
        Generate(new AiOptions(provider, model), cancellationToken);
    public Task<TranscriptionResponse> Generate(AiOptions options, CancellationToken cancellationToken = default) =>
        Run(async token =>
        {
            var bytes = await source.Read(token);
            if (!diarize) return new TranscriptionResponse(await Ai.Generate(new TranscribeAudio(bytes, source.Filename, language), options, token));
            var result = await Ai.Generate(new TranscribeSpeakers(bytes, source.Filename, language), options, token);
            return new TranscriptionResponse(new(result.Value.Text, result.Provider, result.Model, result.Usage)) { Segments = result.Value.Segments };
        }, cancellationToken);
}

public static class Embeddings
{
    public static PendingEmbeddings For(IEnumerable<string> inputs) => new(inputs.ToArray());
    public static PendingEmbeddings ForContent(params AIContent[] contents) => ForContents([contents]);
    public static PendingEmbeddings ForContents(IEnumerable<IEnumerable<AIContent>> inputs) =>
        new(new GenerateEmbeddings([]) { ContentInputs = inputs.Select(parts => (IReadOnlyList<AIContent>)parts.ToArray()).ToArray() });
    public static AiFake Fake(params IReadOnlyList<float[]>[] responses)
    {
        var fake = AiFakes.Install("embeddings");
        foreach (var vectors in responses) fake.Respond<IReadOnlyList<float[]>>(vectors);
        return fake;
    }
    public static void AssertGenerated(Func<GenerateEmbeddings, bool>? predicate = null) => AiFakes.AssertGenerated("embeddings", predicate);
    public static void AssertNotGenerated(Func<GenerateEmbeddings, bool>? predicate = null) => AiFakes.AssertNotGenerated("embeddings", predicate);
    public static void AssertNothingGenerated() => AssertNotGenerated();
}

public sealed class PendingEmbeddings : PendingGeneration<PendingEmbeddings>
{
    GenerateEmbeddings request;
    public PendingEmbeddings(IReadOnlyList<string> inputs) => request = new(inputs);
    internal PendingEmbeddings(GenerateEmbeddings request) => this.request = request;
    public PendingEmbeddings Dimensions(int dimensions) { request = request with { Dimensions = dimensions }; return this; }
    public PendingEmbeddings Cache(TimeSpan duration, string? store = null)
    {
        request = request with { CacheDuration = duration, CacheStore = store };
        return this;
    }
    public Task<EmbeddingsResponse> Generate(string? provider = null, string? model = null, CancellationToken cancellationToken = default) =>
        Generate(new AiOptions(provider, model), cancellationToken);
    public Task<EmbeddingsResponse> Generate(AiOptions options, CancellationToken cancellationToken = default) =>
        Run(async token => new EmbeddingsResponse(await Ai.Generate(request, options, token)), cancellationToken);
}

public static class Reranking
{
    public static PendingReranking Of(IEnumerable<string> documents) => new(documents.ToArray());
    public static AiFake Fake(params IReadOnlyList<RankedDocument>[] responses)
    {
        var fake = AiFakes.Install("reranking");
        foreach (var documents in responses) fake.Respond<IReadOnlyList<RankedDocument>>(documents);
        return fake;
    }
    public static void AssertReranked(Func<RerankDocuments, bool>? predicate = null) => AiFakes.AssertGenerated("reranking", predicate);
    public static void AssertNotReranked(Func<RerankDocuments, bool>? predicate = null) => AiFakes.AssertNotGenerated("reranking", predicate);
    public static void AssertNothingReranked() => AssertNotReranked();
}

public sealed class PendingReranking(IReadOnlyList<string> documents) : PendingGeneration<PendingReranking>
{
    int? limit;
    public PendingReranking Limit(int count) { limit = count; return this; }
    public Task<RerankingResponse> Rerank(string query, string? provider = null, string? model = null, CancellationToken cancellationToken = default) =>
        Rerank(query, new AiOptions(provider, model), cancellationToken);
    public Task<RerankingResponse> Rerank(string query, AiOptions options, CancellationToken cancellationToken = default) =>
        Run(async token => new RerankingResponse(await Ai.Generate(new RerankDocuments(query, documents, limit), options, token)), cancellationToken);
}

/// <summary>Chat-based label classification; labels are checked against a constrained schema.</summary>
public static class Classification
{
    public static PendingClassification Of(string text) => new(text);
    public static AiFake Fake(params string[] labels)
    {
        var fake = AiFakes.Install("classification");
        foreach (var label in labels) fake.Respond(System.Text.Json.JsonSerializer.Serialize(new { label }));
        return fake;
    }
    public static void AssertClassified(Func<AgentPrompt, bool>? predicate = null) =>
        AiFakes.Required("classification").AssertPrompted(predicate ?? (_ => true));
    public static void AssertNothingClassified() => AiFakes.Required("classification").AssertNeverPrompted();
}

public sealed class PendingClassification(string text) : PendingGeneration<PendingClassification>
{
    IReadOnlyList<string> labels = [];
    public PendingClassification Labels(params string[] choices) { labels = [.. choices]; return this; }
    public Task<string> Classify(string? provider = null, string? model = null, CancellationToken cancellationToken = default) =>
        Classify(new AiOptions(provider, model), cancellationToken);
    public Task<string> Classify(AiOptions options, CancellationToken cancellationToken = default) =>
        Run(token => Classifier().Classify(text, labels, options, token), cancellationToken);

    /// <summary>Answer a yes/no question about the text, with the model's estimated probability of the answer.</summary>
    public Task<ClassificationResult<bool>> Boolean(string question, string? provider = null, string? model = null, CancellationToken cancellationToken = default) =>
        Boolean(question, new AiOptions(provider, model), cancellationToken);
    public Task<ClassificationResult<bool>> Boolean(string question, AiOptions options, CancellationToken cancellationToken = default) =>
        Run(async token =>
        {
            var (choice, probabilities) = await Classifier().Probabilities(text, question, ["yes", "no"], options, token);
            return new ClassificationResult<bool>(choice == "yes", probabilities[choice], probabilities);
        }, cancellationToken);

    /// <summary>Choose one option, with an estimated probability for every option (normalized to sum to 1).</summary>
    public Task<ClassificationResult<string>> Choice(string question, IReadOnlyList<string> options, string? provider = null, string? model = null,
        CancellationToken cancellationToken = default) => Choice(question, options, new AiOptions(provider, model), cancellationToken);
    public Task<ClassificationResult<string>> Choice(string question, IReadOnlyList<string> options, AiOptions aiOptions, CancellationToken cancellationToken = default) =>
        Run(async token =>
        {
            var (choice, probabilities) = await Classifier().Probabilities(text, question, options, aiOptions, token);
            return new ClassificationResult<string>(choice, probabilities[choice], probabilities);
        }, cancellationToken);

    /// <summary>Score the text on an integer scale, with the model's confidence in that score.</summary>
    public Task<ClassificationResult<int>> Score(string question, int min = 1, int max = 10, string? provider = null, string? model = null,
        CancellationToken cancellationToken = default) => Score(question, min, max, new AiOptions(provider, model), cancellationToken);
    public Task<ClassificationResult<int>> Score(string question, int min, int max, AiOptions options, CancellationToken cancellationToken = default)
    {
        if (min >= max || max - min > 100) throw new ArgumentException("Use a score range with 2 to 101 values.");
        var scale = Enumerable.Range(min, max - min + 1).Select(n => n.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        return Run(async token =>
        {
            var (choice, probabilities) = await Classifier().Probabilities(text, question, scale, options, token);
            return new ClassificationResult<int>(int.Parse(choice, System.Globalization.CultureInfo.InvariantCulture), probabilities[choice], probabilities);
        }, cancellationToken);
    }

    Agent Classifier() => new(AiFakes.Find("classification") ?? Facade.Resolve<IAi>());
}

/// <summary>
/// A classification answer. Probabilities are the model's own estimates returned through structured output
/// (not token log-probabilities), normalized to sum to 1.
/// </summary>
public sealed record ClassificationResult<T>(T Value, double Confidence, IReadOnlyDictionary<string, double> Probabilities)
{
    public static implicit operator T(ClassificationResult<T> result) => result.Value;
}
