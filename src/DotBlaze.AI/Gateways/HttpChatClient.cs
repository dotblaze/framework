using System.Net;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace DotBlaze.ArtificialIntelligence;

internal abstract class HttpChatClient : IChatClient
{
    readonly IHttpClientFactory factory;
    readonly IConfigurationSection configuration;
    readonly Uri endpoint;
    readonly AiRetry retry;
    protected string Key { get; }
    protected string DefaultModel { get; }
    protected string Provider { get; }

    protected HttpChatClient(IHttpClientFactory factory, string provider, IConfigurationSection configuration,
        string driver, string? defaultModel, string? model, bool requireKey = true)
    {
        this.factory = factory;
        Provider = provider;
        this.configuration = configuration;
        endpoint = AiHttp.Endpoint(configuration, driver);
        retry = AiRetry.From(configuration);
        DefaultModel = model ?? configuration["models:text"] ?? defaultModel
            ?? throw new InvalidOperationException($"Configure ai:providers:{provider}:models:text.");
        ArgumentException.ThrowIfNullOrWhiteSpace(DefaultModel);
        var info = AiProviders.Find(driver);
        var variable = info?.KeyVariable ?? driver.ToUpperInvariant() + "_API_KEY";
        Key = configuration["key"] ?? (requireKey ? info is null ? Environment.GetEnvironmentVariable(variable) : AiProviders.Key(configuration, info) : null) ?? "";
        if (requireKey && string.IsNullOrWhiteSpace(Key))
            throw new InvalidOperationException($"Configure ai:providers:{provider}:key or {variable}.");
    }

    protected abstract HttpRequestMessage Request(IReadOnlyList<ChatMessage> messages, ChatOptions options, bool stream);
    protected abstract ChatResponse ParseResponse(JsonElement response);
    protected abstract IAsyncEnumerable<ChatResponseUpdate> ParseStream(Stream stream, CancellationToken cancellationToken);
    protected virtual ChatResponse ParseResponse(JsonElement response, ChatOptions options) => ParseResponse(response);
    protected virtual IAsyncEnumerable<ChatResponseUpdate> ParseStream(Stream stream, ChatOptions options, CancellationToken cancellationToken) =>
        ParseStream(stream, cancellationToken);

    protected byte[] ContinuationIdentity(string provider) => System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
    {
        Provider = provider, Endpoint = endpoint.AbsoluteUri, Key,
        Headers = configuration.GetSection("headers").GetChildren().OrderBy(h => h.Key, StringComparer.OrdinalIgnoreCase)
            .Select(h => new { Name = h.Key.ToLowerInvariant(), h.Value }).ToArray(),
    }));

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        options = options?.Clone() ?? new();
        options.ModelId ??= DefaultModel;
        using var client = factory.CreateClient("DotBlaze.AI");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(client.Timeout);
        cancellationToken = deadline.Token;
        var history = messages.ToList();
        using var response = await retry.Send(client, () => Prepare(history, options, stream: false), SideEffects(options), cancellationToken);
        await AiHttp.EnsureSuccess(response, cancellationToken);
        using var data = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        AiHttp.ThrowError(data.RootElement);
        var result = ParseResponse(data.RootElement, options);
        result.ModelId ??= options.ModelId;
        return result;
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        options = options?.Clone() ?? new();
        options.ModelId ??= DefaultModel;
        using var client = factory.CreateClient("DotBlaze.AI");
        // ResponseHeadersRead does not apply HttpClient.Timeout to subsequent body reads.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(client.Timeout);
        cancellationToken = deadline.Token;
        var history = messages.ToList();
        using var response = await retry.Send(client, () => Prepare(history, options, stream: true), SideEffects(options), cancellationToken);
        await AiHttp.EnsureSuccess(response, cancellationToken);
        if (response.Content.Headers.ContentType?.MediaType != "text/event-stream")
            throw new InvalidDataException("The AI provider did not return a server-sent event stream.");
        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        await foreach (var update in ParseStream(body, options, cancellationToken))
        {
            update.ModelId ??= options.ModelId;
            yield return update;
        }
    }

    /// <summary>Whether sending this request creates remote state, so it may be retried only after the provider rejected it (429).</summary>
    protected virtual bool SideEffects(ChatOptions options) => false;

    protected virtual void ValidateOptions(IReadOnlyList<ChatMessage> messages, ChatOptions options, bool stream)
    {
        if (options.ConversationId is not null || options.ContinuationToken is not null || options.AllowBackgroundResponses == true)
            throw new NotSupportedException("Use Agent.Continue() for stored history. Native provider continuation tokens/background responses are not supported by this gateway.");
        if (options.RawRepresentationFactory is not null)
            throw new NotSupportedException("RawRepresentationFactory is not supported by this HTTP gateway.");
    }

    HttpRequestMessage Prepare(IEnumerable<ChatMessage> messages, ChatOptions options, bool stream)
    {
        var history = messages.ToList();
        ValidateOptions(history, options, stream);
        var request = Request(history, options, stream);
        try
        {
            request.RequestUri = new Uri(endpoint, request.RequestUri!);
            AiHttp.Headers(request, configuration);
            return request;
        }
        catch { request.Dispose(); throw; }
    }

    protected static HttpRequestMessage Post(string path, JsonObject body) =>
        new(HttpMethod.Post, path) { Content = JsonContent.Create(body) };

    protected static async IAsyncEnumerable<JsonElement> Events(Stream stream, [EnumeratorCancellation] CancellationToken token)
    {
        await foreach (var item in SseParser.Create(stream).EnumerateAsync(token))
        {
            if (item.Data == "[DONE]") yield break;
            using var document = JsonDocument.Parse(item.Data);
            AiHttp.ThrowError(document.RootElement);
            yield return document.RootElement.Clone();
        }
    }

    protected static JsonNode? Node(object? value) => JsonSerializer.SerializeToNode(value);
    protected static string? String(JsonElement value, string name) =>
        value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String ? property.GetString() : null;
    protected static long? Count(JsonElement value, string name) =>
        value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.Number && property.TryGetInt64(out var number) ? number : null;
    protected static Dictionary<string, object?> Arguments(JsonElement value) =>
        value.ValueKind == JsonValueKind.Object ? value.Deserialize<Dictionary<string, object?>>()!
            : throw new JsonException("Tool arguments must be a JSON object.");

    protected static string ResultText(FunctionResultContent result)
    {
        if (result.Exception is not null) return "The tool call failed.";
        var value = JsonSerializer.SerializeToElement(result.Result);
        return value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
    }

    protected static JsonArray SystemText(IReadOnlyList<ChatMessage> messages, ChatOptions options)
    {
        var parts = new JsonArray();
        if (!string.IsNullOrEmpty(options.Instructions)) parts.Add(new JsonObject { ["text"] = options.Instructions });
        foreach (var message in messages.Where(IsSystem))
        {
            foreach (var content in message.Contents)
            {
                if (content is not TextContent text) throw new NotSupportedException("System instructions must contain text.");
                parts.Add(new JsonObject { ["text"] = text.Text });
            }
        }
        return parts;
    }

    protected static bool IsSystem(ChatMessage message) => message.Role == ChatRole.System || message.Role == new ChatRole("developer");

    protected static IEnumerable<AIFunctionDeclaration> Functions(ChatOptions options)
    {
        foreach (var tool in options.Tools ?? [])
            yield return tool as AIFunctionDeclaration ?? throw new NotSupportedException("This gateway supports function tools, including MCP AIFunctions.");
    }

    protected static void AddMessage(JsonArray messages, string role, string key, JsonArray parts)
    {
        if (parts.Count == 0) return;
        if (messages.LastOrDefault() is JsonObject previous && previous["role"]?.GetValue<string>() == role)
        {
            foreach (var part in parts) previous[key]!.AsArray().Add(part?.DeepClone());
        }
        else messages.Add(new JsonObject { ["role"] = role, [key] = parts });
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    public void Dispose() { }
}

internal static class AiHttp
{
    internal static void Headers(HttpRequestMessage request, IConfigurationSection config)
    {
        foreach (var header in config.GetSection("headers").GetChildren())
        {
            request.Headers.Remove(header.Key);
            request.Headers.Add(header.Key, header.Value);
        }
    }

    internal static Uri Endpoint(IConfigurationSection config, string driver)
    {
        var resource = driver == "azure" ? config["resource"] : null;
        if (resource is not null && !System.Text.RegularExpressions.Regex.IsMatch(resource, "^[A-Za-z0-9-]+$"))
            throw new ArgumentException("An Azure OpenAI resource name may contain letters, digits, and hyphens only.");
        var url = config["url"] ?? (resource is null ? null : $"https://{resource}.openai.azure.com/openai/v1/")
            ?? AiProviders.Find(driver)?.Url
            ?? throw new InvalidOperationException(driver == "azure"
                ? "An azure provider requires a resource name or a url ending in /openai/v1/."
                : $"The {driver} provider requires a url.");
        if (!Uri.TryCreate(url.TrimEnd('/') + "/", UriKind.Absolute, out var uri)
            || uri.Scheme is not ("https" or "http") || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)
            || !string.IsNullOrEmpty(uri.UserInfo))
            throw new ArgumentException("AI provider url must be an HTTP(S) base URL without credentials, a query, or a fragment.");
        return uri;
    }

    /// <summary>
    /// Like <see cref="HttpResponseMessage.EnsureSuccessStatusCode"/>, but appends the provider's error message
    /// (for example "Invalid value for 'size'") so failures are diagnosable. The status code is preserved for failover.
    /// </summary>
    internal static async Task EnsureSuccess(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode) return;
        string? detail = null;
        try
        {
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancellationToken));
            var buffer = new char[16 * 1024];
            var body = new string(buffer, 0, await reader.ReadBlockAsync(buffer, cancellationToken)).Trim();
            detail = ErrorMessage(body) ?? (body.Length > 0 && body[0] is not ('{' or '[' or '<') ? body : null);
        }
        catch (Exception e) when (e is not OperationCanceledException) { }
        if (detail is { Length: > 1000 }) detail = detail[..1000] + "...";
        throw new HttpRequestException($"Response status code does not indicate success: {(int)response.StatusCode} ({response.ReasonPhrase})."
            + (string.IsNullOrWhiteSpace(detail) ? "" : " " + detail), null, response.StatusCode);
    }

    static string? ErrorMessage(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement.ValueKind == JsonValueKind.Array && document.RootElement.GetArrayLength() > 0
                ? document.RootElement[0] : document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var error = root.TryGetProperty("error", out var e) ? e : root;
            if (error.ValueKind == JsonValueKind.String) return error.GetString();
            if (error.ValueKind != JsonValueKind.Object) return null;
            foreach (var name in new[] { "message", "detail" })
                if (error.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String) return value.GetString();
            return null;
        }
        catch (JsonException) { return null; }
    }

    internal static void ThrowError(JsonElement root)
    {
        if (!root.TryGetProperty("error", out var error) || error.ValueKind == JsonValueKind.Null)
        {
            if (!root.TryGetProperty("type", out var kind) || kind.GetString() != "error") return;
            error = root;
        }
        var hasCode = error.TryGetProperty("code", out var code);
        var category = hasCode && code.ValueKind == JsonValueKind.String ? code.GetString()
            : error.TryGetProperty("type", out var type) ? type.GetString() : null;
        var status = hasCode && code.ValueKind == JsonValueKind.Number ? code.GetInt32()
            : category switch
            {
                "overloaded_error" or "api_error" or "server_error" => 503,
                "rate_limit_error" or "rate_limit_exceeded" => 429,
                "authentication_error" or "invalid_api_key" => 401,
                "permission_error" => 403,
                null => 500,
                _ => 400,
            };
        throw new HttpRequestException(error.TryGetProperty("message", out var message) ? message.GetString() : "The AI provider returned an error.",
            null, (HttpStatusCode)status);
    }
}
