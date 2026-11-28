using System.Net.Http.Headers;

namespace DotBlaze.ArtificialIntelligence;

/// <summary>A built-in driver: wire protocol, endpoint, credentials, supported operations, and default models.</summary>
internal sealed record AiDriver(
    string Name,
    string Protocol,
    string? Url,
    string Auth,
    bool RequiresKey,
    IReadOnlyDictionary<string, string> Models,
    string? Cheapest = null,
    string? Smartest = null)
{
    public string KeyVariable => Name.ToUpperInvariant().Replace('-', '_') + "_API_KEY";
    public bool Supports(string operation) => operation switch
    {
        "text" => Protocol is "openai" or "chat-completions" or "anthropic" or "gemini",
        "files" or "vector_stores" => Name is "openai" or "openai-compatible" or "azure" or "gemini",
        _ => Models.ContainsKey(operation) || Name is "openai-compatible" or "azure" or "openrouter" or "ollama"
            && operation is "images" or "audio" or "transcription" or "embeddings",
    };
}

internal static class AiProviders
{
    static readonly Dictionary<string, string> none = [];

    static readonly Dictionary<string, AiDriver> drivers = new[]
    {
        new AiDriver("openai", "openai", "https://api.openai.com/v1/", "bearer", true, new Dictionary<string, string>
        {
            ["text"] = "gpt-4.1-mini", ["images"] = "gpt-image-2", ["audio"] = "gpt-4o-mini-tts",
            ["transcription"] = "whisper-1", ["embeddings"] = "text-embedding-3-small",
        }, "gpt-5-nano", "gpt-5"),
        new AiDriver("anthropic", "anthropic", "https://api.anthropic.com/v1/", "x-api-key", true,
            new Dictionary<string, string> { ["text"] = "claude-sonnet-4-5" }, "claude-haiku-5-5", "claude-opus-5-5"),
        new AiDriver("gemini", "gemini", "https://generativelanguage.googleapis.com/v1beta/", "x-goog-api-key", true, new Dictionary<string, string>
        {
            // Google closed gemini-2.5-flash/-lite/-pro to new users. gemini-2.5-flash-preview-tts intermittently
            // finishes with OTHER and no audio; gemini-3.8-flash-tts is GA and returns WAV.
            ["text"] = "gemini-3.5-flash", ["images"] = "gemini-2.5-flash-image", ["audio"] = "gemini-3.8-flash-tts",
            ["transcription"] = "gemini-3.5-flash", ["embeddings"] = "gemini-embedding-2",
        }, "gemini-3.5-flash-lite", "gemini-3.1-pro-preview"),
        new AiDriver("openai-compatible", "chat-completions", null, "bearer", false, none),
        // Azure OpenAI v1 API: model names are deployment names, so none are assumed.
        new AiDriver("azure", "chat-completions", null, "api-key", true, none),
        new AiDriver("xai", "chat-completions", "https://api.x.ai/v1/", "bearer", true,
            new Dictionary<string, string> { ["text"] = "grok-4", ["images"] = "grok-2-image" }, "grok-3-mini", "grok-4"),
        new AiDriver("groq", "chat-completions", "https://api.groq.com/openai/v1/", "bearer", true,
            new Dictionary<string, string> { ["text"] = "llama-3.3-70b-versatile", ["transcription"] = "whisper-large-v3-turbo" },
            "llama-3.1-8b-instant", "openai/gpt-oss-120b"),
        new AiDriver("mistral", "chat-completions", "https://api.mistral.ai/v1/", "bearer", true,
            new Dictionary<string, string> { ["text"] = "mistral-medium-latest", ["embeddings"] = "mistral-embed", ["transcription"] = "voxtral-mini-latest" },
            "mistral-small-latest", "mistral-large-latest"),
        new AiDriver("deepseek", "chat-completions", "https://api.deepseek.com/v1/", "bearer", true,
            new Dictionary<string, string> { ["text"] = "deepseek-chat" }, "deepseek-chat", "deepseek-reasoner"),
        new AiDriver("openrouter", "chat-completions", "https://openrouter.ai/api/v1/", "bearer", true, none),
        new AiDriver("ollama", "chat-completions", "http://localhost:11434/v1/", "bearer", false, none),
        new AiDriver("cohere", "cohere", "https://api.cohere.com/v2/", "bearer", true,
            new Dictionary<string, string> { ["reranking"] = "rerank-v3.5", ["embeddings"] = "embed-v4.0" }),
        new AiDriver("jina", "jina", "https://api.jina.ai/v1/", "bearer", true,
            new Dictionary<string, string> { ["embeddings"] = "jina-embeddings-v3", ["reranking"] = "jina-reranker-v2-base-multilingual" }),
        new AiDriver("voyageai", "voyageai", "https://api.voyageai.com/v1/", "bearer", true,
            new Dictionary<string, string> { ["embeddings"] = "voyage-3.5", ["reranking"] = "rerank-2.5" }),
        new AiDriver("elevenlabs", "elevenlabs", "https://api.elevenlabs.io/v1/", "xi-api-key", true,
            new Dictionary<string, string> { ["audio"] = "eleven_multilingual_v2", ["transcription"] = "scribe_v1" }),
    }.ToDictionary(d => d.Name);

    internal static IReadOnlyCollection<string> Names => drivers.Keys;

    internal static AiDriver? Find(string driver) => drivers.GetValueOrDefault(driver);

    internal static string? TierModel(string driver, AiModelTier tier) => Find(driver) is { } d
        ? tier == AiModelTier.Cheapest ? d.Cheapest : d.Smartest : null;

    internal static string? Key(Microsoft.Extensions.Configuration.IConfigurationSection config, AiDriver driver) =>
        config["key"] ?? Environment.GetEnvironmentVariable(driver.KeyVariable)
        ?? (driver.Name == "azure" ? Environment.GetEnvironmentVariable("AZURE_OPENAI_API_KEY") : null);

    internal static void Authorize(HttpRequestMessage request, AiDriver driver, string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        if (driver.Auth == "bearer") request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        else request.Headers.TryAddWithoutValidation(driver.Auth, key);
    }
}
