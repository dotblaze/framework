using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;

namespace DotBlaze.ArtificialIntelligence;

/// <summary>Embeddings and reranking for Cohere, Jina, and Voyage AI.</summary>
internal static class RetrievalGeneration
{
    static readonly JsonSerializerOptions json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    internal static HttpRequestMessage Request(string protocol, AiRequest request, string? model) => (protocol, request) switch
    {
        (_, GenerateEmbeddings { ContentInputs: not null }) =>
            throw new NotSupportedException("Multimodal embeddings require the Gemini driver or a custom generator."),
        ("cohere", GenerateEmbeddings r) => Post("embed", new
        {
            model, texts = r.Inputs, input_type = "search_document", embedding_types = new[] { "float" }, output_dimension = r.Dimensions,
        }),
        ("cohere", RerankDocuments r) => Post("rerank", new { model, query = r.Query, documents = r.Documents, top_n = r.Top }),
        ("jina", GenerateEmbeddings r) => Post("embeddings", new { model, input = r.Inputs, dimensions = r.Dimensions }),
        ("jina", RerankDocuments r) => Post("rerank", new { model, query = r.Query, documents = r.Documents, top_n = r.Top, return_documents = false }),
        ("voyageai", GenerateEmbeddings r) => Post("embeddings", new { model, input = r.Inputs, output_dimension = r.Dimensions }),
        ("voyageai", RerankDocuments r) => Post("rerank", new { model, query = r.Query, documents = r.Documents, top_k = r.Top }),
        _ => throw new NotSupportedException($"{protocol} does not support {request.Operation}."),
    };

    internal static object Parse(string protocol, AiRequest request, JsonElement root) => request switch
    {
        GenerateEmbeddings r when protocol == "cohere" => Checked(root.GetProperty("embeddings").GetProperty("float").EnumerateArray()
            .Select(v => v.EnumerateArray().Select(n => n.GetSingle()).ToArray()).ToList(), r),
        GenerateEmbeddings r => Checked(root.GetProperty("data").EnumerateArray().OrderBy(i => i.GetProperty("index").GetInt32())
            .Select(i => i.GetProperty("embedding").EnumerateArray().Select(n => n.GetSingle()).ToArray()).ToList(), r),
        RerankDocuments r => Rankings(root.TryGetProperty("results", out var results) ? results : root.GetProperty("data"), r),
        _ => throw new NotSupportedException(),
    };

    internal static IReadOnlyList<float[]> Checked(List<float[]> vectors, GenerateEmbeddings request)
    {
        if (vectors.Count != request.InputCount) throw new JsonException("Embedding count does not match the input count.");
        if (vectors.Any(v => v.Length == 0 || v.Length != vectors[0].Length || v.Any(n => !float.IsFinite(n)))
            || (request.Dimensions is { } d && vectors[0].Length != d))
            throw new JsonException("Invalid embedding dimensions or values.");
        return vectors;
    }

    internal static IReadOnlyList<RankedDocument> Rankings(JsonElement items, RerankDocuments request)
    {
        var results = new List<RankedDocument>();
        foreach (var item in items.EnumerateArray())
        {
            var index = item.GetProperty("index").GetInt32();
            var score = item.GetProperty("relevance_score").GetDouble();
            if (index < 0 || index >= request.Documents.Count || !double.IsFinite(score) || results.Any(r => r.Index == index))
                throw new JsonException("Invalid reranking index or score.");
            results.Add(new(index, request.Documents[index], score));
        }
        return results.OrderByDescending(r => r.Score).ToList();
    }

    static HttpRequestMessage Post(string path, object body) => new(HttpMethod.Post, path) { Content = JsonContent.Create(body, options: json) };
}

/// <summary>ElevenLabs text-to-speech and speech-to-text (Scribe, with speaker diarization).</summary>
internal static class ElevenLabsGeneration
{
    internal static HttpRequestMessage Request(AiRequest request, string? model)
    {
        switch (request)
        {
            case GenerateSpeech speech:
                var format = speech.Format switch
                {
                    "mp3" => "mp3_44100_128",
                    "pcm" => "pcm_24000",
                    "opus" => "opus_48000_128",
                    _ => throw new NotSupportedException("ElevenLabs speech supports mp3, pcm, or opus."),
                };
                // "alloy" is the SDK-wide default voice; ElevenLabs needs a voice ID.
                if (speech.Voice == "alloy") throw new ArgumentException("Choose an ElevenLabs voice ID with Voice(...).");
                return new(HttpMethod.Post, $"text-to-speech/{Uri.EscapeDataString(speech.Voice)}?output_format={format}")
                {
                    Content = JsonContent.Create(new { text = speech.Text, model_id = model }),
                };
            case TranscribeAudio or TranscribeSpeakers:
                var (data, filename, language) = request switch
                {
                    TranscribeAudio a => (a.Data, a.Filename, a.Language),
                    TranscribeSpeakers s => (s.Data, s.Filename, s.Language),
                    _ => throw new InvalidOperationException(),
                };
                var content = new MultipartFormDataContent
                {
                    { new ByteArrayContent(data), "file", Path.GetFileName(filename) },
                    { new StringContent(model!), "model_id" },
                    { new StringContent(request is TranscribeSpeakers ? "true" : "false"), "diarize" },
                };
                if (language is not null) content.Add(new StringContent(language), "language_code");
                return new(HttpMethod.Post, "speech-to-text") { Content = content };
            default:
                throw new NotSupportedException($"ElevenLabs does not support {request.Operation}.");
        }
    }

    internal static object Parse(AiRequest request, JsonElement root)
    {
        var text = root.GetProperty("text").GetString() ?? throw new JsonException("Missing transcription text.");
        if (request is TranscribeAudio) return text;
        var segments = new List<TranscriptSegment>();
        foreach (var word in root.TryGetProperty("words", out var words) ? words.EnumerateArray() : Enumerable.Empty<JsonElement>())
        {
            if (word.TryGetProperty("type", out var type) && type.GetString() == "audio_event") continue;
            var speaker = word.TryGetProperty("speaker_id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString()! : "speaker_0";
            var (value, start, end) = (word.GetProperty("text").GetString() ?? "", word.GetProperty("start").GetDouble(), word.GetProperty("end").GetDouble());
            if (!double.IsFinite(start) || !double.IsFinite(end) || start < 0 || end < start) throw new JsonException("Invalid transcript segment.");
            if (segments.Count > 0 && segments[^1].Speaker == speaker)
                segments[^1] = segments[^1] with { Text = segments[^1].Text + value, End = end };
            else if (!string.IsNullOrWhiteSpace(value)) segments.Add(new(speaker, value.TrimStart(), start, end));
        }
        return new DiarizedTranscript(text, segments.Select(s => s with { Text = s.Text.Trim() }).ToList());
    }
}

/// <summary>Gemini Files API and File Search stores.</summary>
internal static class GeminiStorage
{
    internal static HttpRequestMessage Request(AiRequest request) => request switch
    {
        UploadAiFile r => Upload(r),
        GetAiFile r => new(HttpMethod.Get, Name("files", r.Id)),
        DeleteAiFile r => new(HttpMethod.Delete, Name("files", r.Id)),
        DownloadAiFile => throw new NotSupportedException("The Gemini Files API does not support downloading uploaded files."),
        CreateVectorStore { FileIds.Count: > 0 } =>
            throw new NotSupportedException("Create the Gemini file search store first, then Add each file."),
        CreateVectorStore r => new(HttpMethod.Post, "fileSearchStores") { Content = JsonContent.Create(new { displayName = r.Name }) },
        GetVectorStore r => new(HttpMethod.Get, Name("fileSearchStores", r.Id)),
        DeleteVectorStore r => new(HttpMethod.Delete, Name("fileSearchStores", r.Id) + "?force=true"),
        AddVectorStoreFile r => new(HttpMethod.Post, Name("fileSearchStores", r.StoreId) + ":importFile")
        {
            Content = JsonContent.Create(new
            {
                fileName = Name("files", r.FileId),
                customMetadata = r.Attributes?.Select(a => Metadata(a.Key, a.Value)).ToArray(),
            }, options: new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull }),
        },
        RemoveVectorStoreFile => throw new NotSupportedException("Gemini file search stores remove documents, not files; delete the document with Google's API."),
        SearchVectorStore => throw new NotSupportedException("Gemini file search runs inside generation: add a HostedFileSearchTool to an agent."),
        _ => throw new NotSupportedException($"Unknown AI request: {request.GetType().Name}."),
    };

    internal static object Parse(AiRequest request, JsonElement root) => request switch
    {
        UploadAiFile or GetAiFile => File(root.TryGetProperty("file", out var file) ? file : root),
        DeleteAiFile or DeleteVectorStore => true,
        CreateVectorStore or GetVectorStore => new AiVectorStore(root.GetProperty("name").GetString()!,
            root.TryGetProperty("displayName", out var name) ? name.GetString()! : root.GetProperty("name").GetString()!,
            Count(root, "pendingDocumentsCount") > 0 ? "in_progress" : "completed"),
        AddVectorStoreFile r => new VectorStoreFile(Name("files", r.FileId),
            root.TryGetProperty("done", out var done) && done.GetBoolean() ? "completed" : "in_progress"),
        _ => throw new NotSupportedException(),
    };

    static HttpRequestMessage Upload(UploadAiFile request)
    {
        if (request.ProviderOptions.Count > 0)
            throw new NotSupportedException("Provider options for Gemini file uploads are not supported.");
        var metadata = JsonContent.Create(new { file = new { display_name = Path.GetFileName(request.Filename) } });
        var bytes = new ByteArrayContent(request.Data);
        bytes.Headers.ContentType = new MediaTypeHeaderValue(MediaType(request.Filename));
        var content = new MultipartContent("related") { metadata, bytes };
        var message = new HttpRequestMessage(HttpMethod.Post, "../upload/v1beta/files") { Content = content };
        message.Headers.Add("X-Goog-Upload-Protocol", "multipart");
        return message;
    }

    static AiFile File(JsonElement file) => new(file.GetProperty("name").GetString()!,
        file.TryGetProperty("displayName", out var name) ? name.GetString()! : file.GetProperty("name").GetString()!,
        file.TryGetProperty("sizeBytes", out var size) ? long.Parse(size.ToString(), System.Globalization.CultureInfo.InvariantCulture) : 0,
        "gemini");

    static long Count(JsonElement root, string name) => root.TryGetProperty(name, out var value)
        ? long.Parse(value.ToString(), System.Globalization.CultureInfo.InvariantCulture) : 0;

    static object Metadata(string key, object value) => value switch
    {
        string text => new { key, stringValue = text },
        bool flag => new { key, stringValue = flag ? "true" : "false" },
        _ => new { key, numericValue = Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture) },
    };

    /// <summary>Accepts "files/abc" or "abc" and returns a validated, escaped resource name.</summary>
    internal static string Name(string collection, string id)
    {
        var value = id.StartsWith(collection + "/", StringComparison.Ordinal) ? id[(collection.Length + 1)..] : id;
        if (string.IsNullOrWhiteSpace(value) || value.Contains('/') || value is "." or "..")
            throw new ArgumentException("Invalid remote resource ID.");
        return collection + "/" + Uri.EscapeDataString(value);
    }

    static string MediaType(string filename) => Path.GetExtension(filename).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf", ".txt" => "text/plain", ".md" => "text/markdown", ".html" or ".htm" => "text/html",
        ".csv" => "text/csv", ".json" => "application/json", ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg",
        ".mp3" => "audio/mpeg", ".wav" => "audio/wav",
        _ => "application/octet-stream",
    };
}
