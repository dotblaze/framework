using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace DotBlaze.ArtificialIntelligence;

/// <summary>Media, retrieval, and storage endpoints for the built-in drivers (see <see cref="AiProviders"/>).</summary>
internal sealed class HttpAiGenerator(string name, IConfigurationSection config, IHttpClientFactory factory) : IAiGenerator
{
    static readonly JsonSerializerOptions json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public async Task<AiResult<T>> Generate<T>(AiRequest<T> request, string? model, CancellationToken cancellationToken)
    {
        var driverName = config["driver"] ?? name;
        var driver = AiProviders.Find(driverName);
        if (driver is null || !driver.Supports(request.Operation))
            throw new NotSupportedException($"Provider '{name}' does not support {request.Operation}; register a keyed IAiGenerator or select another provider.");
        model ??= config[$"models:{request.Operation}"] ?? DefaultModel(driverName, request);
        if (request.Operation is not ("files" or "vector_stores") && string.IsNullOrWhiteSpace(model))
            throw new InvalidOperationException($"Configure ai:providers:{name}:models:{request.Operation}.");

        using var http = factory.CreateClient("DotBlaze.AI");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(http.Timeout);
        cancellationToken = deadline.Token;
        var protocol = driver.Protocol;
        var key = driver.RequiresKey ? AiProviders.Key(config, driver) : config["key"];
        if (driver.RequiresKey && string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException($"Configure ai:providers:{name}:key or {driver.KeyVariable}.");
        var endpoint = AiHttp.Endpoint(config, driverName);
        HttpRequestMessage Create()
        {
            var message = protocol switch
            {
                "gemini" when request.Operation is "files" or "vector_stores" => GeminiStorage.Request(request),
                "gemini" => GeminiGeneration.Request(request, model!),
                _ when driverName == "mistral" && request.Operation == "transcription" => MistralTranscription.Request(request, model),
                "elevenlabs" => ElevenLabsGeneration.Request(request, model),
                "cohere" or "jina" or "voyageai" => RetrievalGeneration.Request(protocol, request, model),
                _ => Request(request, model),
            };
            try
            {
                message.RequestUri = new Uri(endpoint, message.RequestUri!);
                AiProviders.Authorize(message, driver, key);
                AiHttp.Headers(message, config);
                return message;
            }
            catch { message.Dispose(); throw; }
        }
        // Uploads and store changes create remote state; reads, searches and deletes of a known ID can be repeated.
        var sideEffects = request.Operation is "files" or "vector_stores" && request is not (GetAiFile or DownloadAiFile or GetVectorStore
            or DeleteAiFile or DeleteVectorStore or RemoveVectorStoreFile or SearchVectorStore);
        using var response = await AiRetry.From(config).Send(http, Create, sideEffects, cancellationToken);
        await AiHttp.EnsureSuccess(response, cancellationToken);
        if (protocol != "gemini" && request is GenerateSpeech or DownloadAiFile)
            return new((T)(object)await response.Content.ReadAsByteArrayAsync(cancellationToken), name, model);
        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        var root = document.RootElement;
        AiHttp.ThrowError(root);
        var value = protocol switch
        {
            "gemini" when request.Operation is "files" or "vector_stores" => GeminiStorage.Parse(request, root),
            "gemini" => GeminiGeneration.Parse(request, root),
            _ when driverName == "mistral" && request.Operation == "transcription" => MistralTranscription.Parse(request, root),
            "elevenlabs" => ElevenLabsGeneration.Parse(request, root),
            "cohere" or "jina" or "voyageai" => RetrievalGeneration.Parse(protocol, request, root),
            _ => Parse(request, root),
        };
        return new((T)value, name, root.TryGetProperty("model", out var actual) && actual.ValueKind == JsonValueKind.String ? actual.GetString() : model,
            protocol == "gemini" ? GeminiGeneration.Usage(root) : Usage(root));
    }

    internal static string? DefaultModel(string driver, AiRequest request) => (driver, request) switch
    {
        ("openai", TranscribeSpeakers) => "gpt-4o-transcribe-diarize",
        _ => AiProviders.Find(driver)?.Models.GetValueOrDefault(request.Operation),
    };

    static HttpRequestMessage Request(AiRequest request, string? model) => request switch
    {
        GenerateImages r when r.Attachments.Count > 0 => ImageEdit(r, model),
        GenerateImages r => Post("images/generations", new { model, prompt = r.Prompt, n = r.Count, size = r.Size, quality = r.Quality }),
        GenerateSpeech r => Post("audio/speech", new { model, input = r.Text, voice = r.Voice, response_format = r.Format, instructions = r.Instructions }),
        TranscribeAudio r => Multipart("audio/transcriptions", r.Data, r.Filename,
            new() { ["model"] = model, ["language"] = r.Language, ["response_format"] = "json" }),
        TranscribeSpeakers r => Multipart("audio/transcriptions", r.Data, r.Filename,
            new() { ["model"] = model, ["language"] = r.Language, ["response_format"] = "diarized_json", ["chunking_strategy"] = "auto" }),
        GenerateEmbeddings { ContentInputs: not null } => throw new NotSupportedException("Multimodal embeddings require the Gemini driver or a custom generator."),
        GenerateEmbeddings r => Post("embeddings", new { model, input = r.Inputs, dimensions = r.Dimensions, encoding_format = "float" }),
        RerankDocuments r => Post("rerank", new { model, query = r.Query, documents = r.Documents, top_n = r.Top }),
        UploadAiFile r => Upload(r),
        GetAiFile r => new(HttpMethod.Get, "files/" + Id(r.Id)),
        DownloadAiFile r => new(HttpMethod.Get, "files/" + Id(r.Id) + "/content"),
        DeleteAiFile r => new(HttpMethod.Delete, "files/" + Id(r.Id)),
        CreateVectorStore r => Post("vector_stores", new { name = r.Name, file_ids = r.FileIds }),
        GetVectorStore r => new(HttpMethod.Get, "vector_stores/" + Id(r.Id)),
        DeleteVectorStore r => new(HttpMethod.Delete, "vector_stores/" + Id(r.Id)),
        AddVectorStoreFile r => Post("vector_stores/" + Id(r.StoreId) + "/files", new { file_id = r.FileId, attributes = r.Attributes }),
        RemoveVectorStoreFile r => new(HttpMethod.Delete, "vector_stores/" + Id(r.StoreId) + "/files/" + Id(r.FileId)),
        SearchVectorStore r => Post("vector_stores/" + Id(r.StoreId) + "/search", new { query = r.Query, max_num_results = r.Limit, filters = r.Filter?.ToProviderFilter() }),
        _ => throw new NotSupportedException($"Unknown AI request: {request.GetType().Name}."),
    };

    static HttpRequestMessage Post(string path, object body) => new(HttpMethod.Post, path) { Content = JsonContent.Create(body, options: json) };

    static HttpRequestMessage ImageEdit(GenerateImages request, string? model)
    {
        var content = new MultipartFormDataContent
        {
            { new StringContent(model!), "model" },
            { new StringContent(request.Prompt), "prompt" },
            { new StringContent(request.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)), "n" },
            { new StringContent(request.Size), "size" },
        };
        if (request.Quality is not null) content.Add(new StringContent(request.Quality), "quality");
        foreach (var image in request.Attachments)
        {
            var bytes = new ByteArrayContent(image.Data.ToArray());
            bytes.Headers.ContentType = new MediaTypeHeaderValue(image.MediaType);
            var extension = image.MediaType switch { "image/jpeg" => ".jpg", "image/webp" => ".webp", _ => ".png" };
            content.Add(bytes, "image[]", Path.GetFileName(image.Name ?? "image" + extension));
        }
        return new(HttpMethod.Post, "images/edits") { Content = content };
    }

    static HttpRequestMessage Upload(UploadAiFile request)
    {
        var fields = new Dictionary<string, string?>();
        if (!request.ProviderOptions.ContainsKey("purpose")) fields["purpose"] = request.Purpose;
        foreach (var (key, value) in request.ProviderOptions)
            AddField(key, JsonSerializer.SerializeToElement(value));
        return Multipart("files", request.Data, request.Filename, fields);

        void AddField(string key, JsonElement value)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.Object:
                    if (!value.EnumerateObject().Any()) throw new ArgumentException($"Upload option '{key}' cannot be an empty object.");
                    foreach (var property in value.EnumerateObject()) AddField($"{key}[{property.Name}]", property.Value);
                    break;
                case JsonValueKind.Array:
                    if (value.GetArrayLength() == 0) throw new ArgumentException($"Upload option '{key}' cannot be an empty array.");
                    var index = 0;
                    foreach (var item in value.EnumerateArray()) AddField($"{key}[{index++}]", item);
                    break;
                case JsonValueKind.Null:
                    fields[key] = "";
                    break;
                case JsonValueKind.String:
                    fields[key] = value.GetString();
                    break;
                default:
                    fields[key] = value.GetRawText();
                    break;
            }
        }
    }

    static HttpRequestMessage Multipart(string path, byte[] bytes, string filename, Dictionary<string, string?> fields)
    {
        var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(bytes), "file", Path.GetFileName(filename));
        foreach (var (key, value) in fields)
            if (value is not null) content.Add(new StringContent(value), key);
        return new(HttpMethod.Post, path) { Content = content };
    }

    static string Id(string value)
    {
        if (value is "." or "..") throw new ArgumentException("Invalid remote resource ID.");
        return Uri.EscapeDataString(value);
    }

    static object Parse(AiRequest request, JsonElement root) => request switch
    {
        GenerateImages => root.GetProperty("data").EnumerateArray().Select(item =>
            item.TryGetProperty("b64_json", out var b64) && b64.ValueKind == JsonValueKind.String
                ? new GeneratedImage(Convert.FromBase64String(b64.GetString()!))
                : new GeneratedImage(Url: item.GetProperty("url").GetString())).ToList(),
        TranscribeAudio => root.GetProperty("text").GetString() ?? throw new JsonException("Missing transcription text."),
        TranscribeSpeakers => Transcript(root),
        GenerateEmbeddings r => Embeddings(root, r),
        RerankDocuments r => RetrievalGeneration.Rankings(root.GetProperty("results"), r),
        UploadAiFile or GetAiFile => new AiFile(root.GetProperty("id").GetString()!, root.GetProperty("filename").GetString()!,
            root.GetProperty("bytes").GetInt64(), root.GetProperty("purpose").GetString()!),
        CreateVectorStore or GetVectorStore => new AiVectorStore(root.GetProperty("id").GetString()!, root.GetProperty("name").GetString()!,
            root.GetProperty("status").GetString()!),
        AddVectorStoreFile => new VectorStoreFile(root.GetProperty("id").GetString()!, root.GetProperty("status").GetString()!),
        SearchVectorStore => root.GetProperty("data").EnumerateArray().Select(item => new VectorSearchResult(
            item.GetProperty("file_id").GetString()!, item.GetProperty("filename").GetString()!, item.GetProperty("score").GetDouble(),
            string.Join("\n", item.GetProperty("content").EnumerateArray().Where(c => c.GetProperty("type").GetString() == "text")
                .Select(c => c.GetProperty("text").GetString())))).ToList(),
        DeleteAiFile or DeleteVectorStore or RemoveVectorStoreFile => root.GetProperty("deleted").GetBoolean(),
        _ => throw new NotSupportedException($"Unknown AI response: {request.GetType().Name}."),
    };

    static IReadOnlyList<float[]> Embeddings(JsonElement root, GenerateEmbeddings request)
    {
        var items = root.GetProperty("data").EnumerateArray().OrderBy(i => i.GetProperty("index").GetInt32()).ToList();
        if (items.Count != request.Inputs.Count) throw new JsonException("Embedding count does not match the input count.");
        var vectors = new List<float[]>();
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].GetProperty("index").GetInt32() != i) throw new JsonException("Invalid embedding index.");
            var vector = items[i].GetProperty("embedding").EnumerateArray().Select(n => n.GetSingle()).ToArray();
            if (vector.Length == 0 || vector.Any(n => !float.IsFinite(n)) || (request.Dimensions is { } d && vector.Length != d)
                || (vectors.Count > 0 && vector.Length != vectors[0].Length))
                throw new JsonException("Invalid embedding dimensions or values.");
            vectors.Add(vector);
        }
        return vectors;
    }

    static DiarizedTranscript Transcript(JsonElement root)
    {
        var transcript = root.Deserialize<DiarizedTranscript>(Agent.Json) ?? throw new JsonException("Missing diarized transcript.");
        foreach (var segment in transcript.Segments)
            if (string.IsNullOrWhiteSpace(segment.Speaker) || !double.IsFinite(segment.Start) || !double.IsFinite(segment.End)
                || segment.Start < 0 || segment.End < segment.Start)
                throw new JsonException("Invalid transcript segment.");
        return transcript;
    }

    static UsageDetails? Usage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var usage)) return null;
        long? Read(string key) => usage.TryGetProperty(key, out var value) && value.TryGetInt64(out var number) ? number : null;
        return new()
        {
            InputTokenCount = Read("input_tokens") ?? Read("prompt_tokens"),
            OutputTokenCount = Read("output_tokens") ?? Read("completion_tokens"),
            TotalTokenCount = Read("total_tokens"),
        };
    }
}
