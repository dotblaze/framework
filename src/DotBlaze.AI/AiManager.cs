using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.ClientModel;
using System.ClientModel.Primitives;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenAI;

namespace DotBlaze.ArtificialIntelligence;

public sealed class AiManager(IConfiguration config, IHttpClientFactory http, IServiceProvider services) : IAi
{
    public IChatClient Chat(AiOptions? options = null) => new ProviderChatClient(this, Choices("text", options));

    public async Task<AiResult<T>> Generate<T>(AiRequest<T> request, AiOptions? options = null, CancellationToken cancellationToken = default)
    {
        request.Validate();
        var choices = Choices(request.Operation, options);
        for (var i = 0; ; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var choice = choices[i];
            var started = Stopwatch.GetTimestamp();
            AiResult<T> result;
            try
            {
                var generator = services.GetKeyedService<IAiGenerator>(choice.Provider)
                    ?? new HttpAiGenerator(choice.Provider, Section(choice.Provider), http);
                result = await generator.Generate(request, choice.Model, cancellationToken);
            }
            // IDs belong to a provider: storage operations must never switch accounts/providers.
            catch (Exception e) when (request.Operation is not ("files" or "vector_stores")
                && i < choices.Count - 1 && Transient(e, cancellationToken)) { continue; }
            Record(choice.Provider, request.Operation, result.Model, result.Usage, started);
            return result with { Provider = choice.Provider };
        }
    }

    IReadOnlyList<AiProviderChoice> Choices(string operation, AiOptions? options)
    {
        var name = options?.Provider ?? config[$"ai:defaults:{operation}"] ?? config["ai:default"] ?? "openai";
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var choices = new List<AiProviderChoice> { new(name, options?.Model) };
        foreach (var fallback in options?.Failover ?? [])
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fallback.Provider);
            choices.Add(fallback);
        }
        return choices;
    }

    IConfigurationSection Section(string name) => config.GetSection($"ai:providers:{name}");

    (IChatClient Client, IDisposable? Lifetime) Client(AiProviderChoice choice)
    {
        if (services.GetKeyedService<IChatClient>(choice.Provider) is { } registered) return (registered, null);
        var section = Section(choice.Provider);
        var driver = section["driver"] ?? choice.Provider;
        if (driver is not ("openai" or "openai-compatible"))
            throw new NotSupportedException($"AI provider '{choice.Provider}' needs a keyed IChatClient, or driver 'openai-compatible'.");
        var model = choice.Model ?? section["models:text"] ?? (driver == "openai" ? "gpt-4.1-mini" : null);
        if (string.IsNullOrWhiteSpace(model)) throw new InvalidOperationException($"Configure ai:providers:{choice.Provider}:models:text.");
        var key = section["key"] ?? (driver == "openai" ? Environment.GetEnvironmentVariable("OPENAI_API_KEY") : null);
        if (driver == "openai" && string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException($"Configure ai:providers:{choice.Provider}:key or OPENAI_API_KEY.");
        var endpoint = HttpAiGenerator.Endpoint(section, driver);
        var client = http.CreateClient("DotBlaze.AI");
        var sdk = new OpenAIClient(new ApiKeyCredential(string.IsNullOrWhiteSpace(key) ? "not-required" : key), new OpenAIClientOptions
        {
            Endpoint = endpoint,
            Transport = new HttpClientPipelineTransport(client),
            RetryPolicy = new ClientRetryPolicy(0),
        });
        return (sdk.GetChatClient(model).AsIChatClient(), client);
    }

    internal static bool Transient(Exception error, CancellationToken token) => !token.IsCancellationRequested && error switch
    {
        ClientResultException e => e.Status is 408 or 429 or >= 500,
        HttpRequestException e => e.StatusCode is null || (int)e.StatusCode is 408 or 429 or >= 500,
        OperationCanceledException => true, // An HTTP timeout, not caller cancellation.
        _ => false,
    };

    void Record(string provider, string operation, string? model, UsageDetails? usage, long started)
    {
        if (!Instrumentation.IsPaused)
            services.GetService<InstrumentationHub>()?.Dispatch(new AiUsageRecorded(provider, operation, model, usage, Stopwatch.GetElapsedTime(started)));
    }

    sealed class ProviderChatClient(AiManager owner, IReadOnlyList<AiProviderChoice> choices) : IChatClient
    {
        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var history = messages.ToList();
            for (var i = 0; ; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var choice = choices[i];
                var (client, lifetime) = owner.Client(choice);
                var started = Stopwatch.GetTimestamp();
                try
                {
                    var response = await client.GetResponseAsync(history, Options(options, choice, i > 0), cancellationToken);
                    owner.Record(choice.Provider, "text", response.ModelId, response.Usage, started);
                    response.AdditionalProperties ??= new();
                    response.AdditionalProperties["dotblaze.provider"] = choice.Provider;
                    return response;
                }
                catch (Exception e) when (i < choices.Count - 1 && Transient(e, cancellationToken)) { }
                finally { if (lifetime is not null) { client.Dispose(); lifetime.Dispose(); } }
            }
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var history = messages.ToList();
            for (var i = 0; i < choices.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var choice = choices[i];
                var (client, lifetime) = owner.Client(choice);
                var started = Stopwatch.GetTimestamp();
                var emitted = false;
                UsageDetails? usage = null;
                string? model = null;
                try
                {
                    await using var stream = client.GetStreamingResponseAsync(history, Options(options, choice, i > 0), cancellationToken).GetAsyncEnumerator(cancellationToken);
                    while (true)
                    {
                        bool next;
                        try { next = await stream.MoveNextAsync(); }
                        catch (Exception e) when (!emitted && i < choices.Count - 1 && Transient(e, cancellationToken)) { break; }
                        if (!next)
                        {
                            owner.Record(choice.Provider, "text", model, usage, started);
                            yield break;
                        }
                        emitted = true;
                        var update = stream.Current;
                        model = update.ModelId ?? model;
                        foreach (var content in update.Contents.OfType<UsageContent>())
                        {
                            usage ??= new();
                            usage.Add(content.Details);
                        }
                        update.AdditionalProperties ??= new();
                        update.AdditionalProperties["dotblaze.provider"] = choice.Provider;
                        yield return update;
                    }
                }
                finally { if (lifetime is not null) { client.Dispose(); lifetime.Dispose(); } }
            }
        }

        ChatOptions Options(ChatOptions? original, AiProviderChoice choice, bool fallback)
        {
            var options = original?.Clone() ?? new();
            if (choice.Model is not null) options.ModelId = choice.Model;
            else if (fallback) options.ModelId = owner.Section(choice.Provider)["models:text"];
            return options;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
        public void Dispose() { }
    }
}
