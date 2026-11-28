using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace DotBlaze.ArtificialIntelligence;

/// <summary>A reusable definition with per-instance conversation state. Use a separate instance for each conversation.</summary>
public class Agent(IAi? ai = null, IConversationStore? conversations = null)
{
    readonly List<ChatMessage> history = [];
    readonly List<AITool> tools = [];
    readonly SemaphoreSlim gate = new(1, 1);
    IReadOnlyList<AITool>? toolOverride;
    string? instructionOverride;
    string? owner;
    int? contextLimit;
    AgentContextBudget? contextBudget;
    public virtual string Instructions { get; init; } = "";
    public virtual IEnumerable<AITool> Tools() => tools;
    public virtual int MaxToolSteps => Attribute<MaxStepsAttribute>()?.Steps ?? 10;
    /// <summary>The default provider followed by its failover providers. Defaults to <see cref="ProviderAttribute"/>.</summary>
    public virtual IReadOnlyList<string>? Providers => Attribute<ProviderAttribute>()?.Providers;
    /// <summary>The default text model. Defaults to <see cref="ModelAttribute"/>.</summary>
    public virtual string? Model => Attribute<ModelAttribute>()?.Model;
    public virtual float? Temperature => Attribute<TemperatureAttribute>()?.Temperature;
    public virtual int? MaxTokens => Attribute<MaxTokensAttribute>()?.Tokens;
    /// <summary>A deadline covering a complete prompt, including tools. Defaults to <see cref="TimeoutAttribute"/>.</summary>
    public virtual TimeSpan? Timeout => Attribute<TimeoutAttribute>() is { } timeout ? TimeSpan.FromSeconds(timeout.Seconds) : null;
    /// <summary>The configured model tier used when neither the call nor <see cref="Model"/> names a model.</summary>
    public virtual AiModelTier ModelTier => Attribute<UseSmartestModelAttribute>() is not null ? AiModelTier.Smartest
        : Attribute<UseCheapestModelAttribute>() is not null ? AiModelTier.Cheapest : AiModelTier.Default;
    /// <summary>Ask providers that support prompt caching (Anthropic) to cache the stable prefix.</summary>
    public virtual bool CachePrompt => Attribute<CachePromptAttribute>() is not null;
    /// <summary>Limit prior user turns sent to the model, retaining complete tool exchanges. Null retains all turns.</summary>
    public virtual int? MaxConversationTurns => null;
    /// <summary>Outer middleware, in declaration order, surrounding the complete tool loop. Wrappers own their inner client.</summary>
    public virtual IEnumerable<Func<IChatClient, IChatClient>> Middleware() => [];
    public string? ConversationId { get; private set; }
    IConversationStore Conversations => conversations ?? Facade.Resolve<IConversationStore>();
    IAi Service => ai is AiFake ? ai : AiFakes.Find(AiFakes.AgentKey(GetType())) ?? ai ?? Facade.Resolve<IAi>();

    public Agent WithInstructions(string instructions) { instructionOverride = instructions; return this; }

    public Agent WithTools(IEnumerable<AITool> available) { toolOverride = available.ToList(); return this; }

    public Agent WithContextLimit(int maxTurns)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxTurns, 1);
        contextLimit = maxTurns;
        return this;
    }

    /// <summary>Bound estimated input tokens, optionally summarizing discarded history with one bounded model call. Does not rewrite stored history.</summary>
    public Agent WithContextTokenBudget(int maxTokens, bool summarize = false, int maxSummaryTokens = 256)
    {
        var budget = new AgentContextBudget(maxTokens, summarize, maxSummaryTokens);
        budget.Validate();
        contextBudget = budget;
        return this;
    }

    public Agent UsingTools(params AITool[] available)
    {
        tools.AddRange(available);
        return this;
    }

    public Agent WithMessages(IEnumerable<ChatMessage> messages)
    {
        if (owner is not null) throw new InvalidOperationException("Stored conversations already supply their history.");
        history.Clear();
        history.AddRange(messages);
        return this;
    }

    /// <summary>Use the authenticated user's ID. The database store requires a non-negative numeric ID, such as "12".</summary>
    public Agent ForUser(string user)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(user);
        if (history.Count > 0) throw new InvalidOperationException("Explicit history cannot be combined with a stored conversation.");
        owner = user;
        ConversationId = null;
        return this;
    }

    public Agent Continue(string conversationId, string asUser)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        ForUser(asUser);
        ConversationId = conversationId;
        return this;
    }

    public Agent ForParticipant(string participant) => ForUser(participant);
    public Agent ContinueOrStart(string? conversationId, string asUser) =>
        conversationId is null ? ForUser(asUser) : Continue(conversationId, asUser);

    public PendingDispatch Queue(string prompt, string? provider = null, string? model = null, AiOptions? options = null,
        IEnumerable<AIContent>? attachments = null, ChatOptions? chatOptions = null) =>
        Queued(prompt, AiOptions.Resolve(options, provider, model), null, attachments, chatOptions).Dispatch();

    public PendingDispatch BroadcastOnQueue(string prompt, Channel channel, string? provider = null, string? model = null, AiOptions? options = null,
        IEnumerable<AIContent>? attachments = null, ChatOptions? chatOptions = null) =>
        Queued(prompt, AiOptions.Resolve(options, provider, model), channel.FullName, attachments, chatOptions).Dispatch();

    public PendingDispatch QueueStructured<T>(string prompt, string? provider = null, string? model = null, AiOptions? options = null,
        IEnumerable<AIContent>? attachments = null, ChatOptions? chatOptions = null) =>
        Queued(prompt, AiOptions.Resolve(options, provider, model), null, attachments, chatOptions, typeof(T)).Dispatch();

    public PendingDispatch QueueClassify(string text, IReadOnlyList<string> labels, string? provider = null, string? model = null,
        AiOptions? options = null, IEnumerable<AIContent>? attachments = null, ChatOptions? chatOptions = null)
    {
        ValidateLabels(labels);
        return Queued(text, AiOptions.Resolve(options, provider, model), null, attachments, chatOptions, labels: labels).Dispatch();
    }

    QueuedAgent Queued(string prompt, AiOptions options, string? channel, IEnumerable<AIContent>? attachments,
        ChatOptions? chatOptions, Type? structuredType = null, IReadOnlyList<string>? labels = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        if (tools.Count > 0 || toolOverride is not null)
            throw new InvalidOperationException("Queued tools must be declared by the agent's Tools() method so the worker can recreate them.");
        return new()
        {
            AgentType = GetType().AssemblyQualifiedName!, Prompt = prompt, Options = options,
            Owner = owner, ConversationId = ConversationId, BroadcastChannel = channel,
            Instructions = instructionOverride ?? Instructions, Messages = [.. history],
            Attachments = AttachmentContents(attachments), ContextLimit = contextLimit, ContextBudget = contextBudget,
            ChatOptions = QueuedChatOptions.Capture(chatOptions), StructuredType = structuredType?.AssemblyQualifiedName,
            Labels = labels?.ToList(),
        };
    }

    public Task<AgentResponse> Prompt(string prompt, AiOptions? options = null, ChatOptions? chatOptions = null,
        CancellationToken cancellationToken = default, string? provider = null, string? model = null, IEnumerable<AIContent>? attachments = null) =>
        PromptCore(prompt, AiOptions.Resolve(options, provider, model), chatOptions, null, cancellationToken, attachments);

    async Task<AgentResponse> PromptCore(string prompt, AiOptions? options, ChatOptions? chatOptions,
        Action<ChatResponse>? validate, CancellationToken cancellationToken, IEnumerable<AIContent>? attachments = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        ValidateLocalOptions(chatOptions);
        await gate.WaitAsync(cancellationToken);
        try
        {
            options = Defaults(options);
            var content = AttachmentContents(attachments);
            var invocation = Guid.NewGuid();
            (Service as AiFake)?.RecordPrompt(new(prompt, GetType(), options) { Attachments = content });
            await AiEvents.Dispatch(new PromptingAgent(invocation, Identity, prompt, options));
            using var deadline = Deadline(cancellationToken);
            var token = deadline?.Token ?? cancellationToken;
            var (messages, stored, start) = await Messages(prompt, content, token);
            using var client = Client(options, invocation);
            var settings = Options(chatOptions);
            var input = contextBudget is null ? messages : await contextBudget.Apply(messages, client, settings, token);
            var response = await client.GetResponseAsync(input, settings, token);
            validate?.Invoke(response);
            await Remember(stored, messages.Skip(start).Concat(response.Messages).ToList(), token);
            var result = new AgentResponse(response, ConversationId) { InvocationId = invocation };
            await AiEvents.Dispatch(new AgentPrompted(invocation, Identity, prompt, result));
            return result;
        }
        finally { gate.Release(); }
    }

    public async Task<StructuredAgentResponse<T>> Structured<T>(string prompt, AiOptions? options = null, ChatOptions? chatOptions = null,
        CancellationToken cancellationToken = default, string? provider = null, string? model = null, IEnumerable<AIContent>? attachments = null)
    {
        var settings = chatOptions?.Clone() ?? new();
        settings.ResponseFormat = ChatResponseFormat.ForJsonSchema<T>(Json);
        T? value = default;
        var response = await PromptCore(prompt, AiOptions.Resolve(options, provider, model), settings, result =>
        {
            value = JsonSerializer.Deserialize<T>(result.Text, Json)
                ?? throw new JsonException("The model returned null instead of structured output.");
            StructuredValidation.Validate(value);
        }, cancellationToken, attachments);
        return new(value!, response);
    }

    /// <summary>Classification uses a constrained JSON schema and verifies the returned label.</summary>
    public async Task<string> Classify(string text, IReadOnlyList<string> labels, AiOptions? options = null, CancellationToken cancellationToken = default) =>
        (await ClassifyResponse(text, labels, options, null, cancellationToken)).Value;

    internal async Task<StructuredAgentResponse<string>> ClassifyResponse(string text, IReadOnlyList<string> labels,
        AiOptions? options, ChatOptions? chatOptions, CancellationToken cancellationToken, IEnumerable<AIContent>? attachments = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ValidateLabels(labels);
        var schema = JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties = new { label = new { type = "string", @enum = labels } },
            required = new[] { "label" },
            additionalProperties = false,
        });
        string? label = null;
        var settings = chatOptions?.Clone() ?? new();
        settings.ResponseFormat = ChatResponseFormat.ForJsonSchema(schema, "classification");
        var response = await PromptCore("Classify the following input using exactly one allowed label.\n\n" + text, options,
            settings, result =>
            {
                using var json = JsonDocument.Parse(result.Text);
                label = json.RootElement.GetProperty("label").GetString();
                if (label is null || !labels.Contains(label, StringComparer.Ordinal))
                    throw new JsonException("The model returned a label outside the allowed set.");
            }, cancellationToken, attachments);
        return new(label!, response);
    }

    static void ValidateLabels(IReadOnlyList<string> labels)
    {
        ArgumentNullException.ThrowIfNull(labels);
        if (labels.Count == 0 || labels.Any(string.IsNullOrWhiteSpace) || labels.Distinct(StringComparer.Ordinal).Count() != labels.Count)
            throw new ArgumentException("Provide distinct, non-empty labels.", nameof(labels));
    }

    internal async Task<(string Choice, IReadOnlyDictionary<string, double> Probabilities)> Probabilities(
        string text, string question, IReadOnlyList<string> options, AiOptions? aiOptions, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        if (options.Count < 2 || options.Any(string.IsNullOrWhiteSpace) || options.Distinct(StringComparer.Ordinal).Count() != options.Count)
            throw new ArgumentException("Provide at least two distinct, non-empty options.", nameof(options));
        var schema = JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties = new
            {
                choice = new { type = "string", @enum = options },
                probabilities = new
                {
                    type = "array",
                    items = new
                    {
                        type = "object",
                        properties = new { option = new { type = "string", @enum = options }, probability = new { type = "number" } },
                        required = new[] { "option", "probability" },
                        additionalProperties = false,
                    },
                },
            },
            required = new[] { "choice", "probabilities" },
            additionalProperties = false,
        });
        string? choice = null;
        Dictionary<string, double> probabilities = [];
        await PromptCore($"Answer the question about the input. Choose exactly one option and estimate the probability (0 to 1) "
            + $"that each option is correct.\n\nQuestion: {question}\nOptions: {string.Join(", ", options)}\n\nInput:\n{text}", aiOptions,
            new ChatOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema(schema, "classification") }, result =>
            {
                using var json = JsonDocument.Parse(result.Text);
                choice = json.RootElement.GetProperty("choice").GetString();
                if (choice is null || !options.Contains(choice, StringComparer.Ordinal))
                    throw new JsonException("The model returned an option outside the allowed set.");
                foreach (var item in json.RootElement.GetProperty("probabilities").EnumerateArray())
                {
                    var option = item.GetProperty("option").GetString()!;
                    var probability = item.GetProperty("probability").GetDouble();
                    if (!options.Contains(option, StringComparer.Ordinal) || !double.IsFinite(probability) || probability < 0)
                        throw new JsonException("The model returned an invalid probability.");
                    probabilities[option] = probabilities.GetValueOrDefault(option) + probability;
                }
            }, cancellationToken);
        var total = probabilities.Values.Sum();
        var normalized = options.ToDictionary(o => o, o => total > 0 ? probabilities.GetValueOrDefault(o) / total : o == choice ? 1d : 0d);
        return (choice!, normalized);
    }

    /// <summary>Stream the response. Chain <see cref="AgentStream.Then(Func{AgentResponse, Task})"/> to run code after full enumeration.</summary>
    public AgentStream Stream(string prompt, AiOptions? options = null, ChatOptions? chatOptions = null,
        CancellationToken cancellationToken = default, string? provider = null, string? model = null,
        IEnumerable<AIContent>? attachments = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        ValidateLocalOptions(chatOptions);
        return new(this, StreamCore(prompt, AiOptions.Resolve(options, provider, model), chatOptions, attachments, cancellationToken));
    }

    async IAsyncEnumerable<ChatResponseUpdate> StreamCore(string prompt, AiOptions options, ChatOptions? chatOptions,
        IEnumerable<AIContent>? attachments, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            options = Defaults(options);
            var content = AttachmentContents(attachments);
            var invocation = Guid.NewGuid();
            (Service as AiFake)?.RecordPrompt(new(prompt, GetType(), options) { Attachments = content });
            await AiEvents.Dispatch(new StreamingAgent(invocation, Identity, prompt, options));
            using var deadline = Deadline(cancellationToken);
            var token = deadline?.Token ?? cancellationToken;
            var (messages, stored, start) = await Messages(prompt, content, token);
            using var client = Client(options, invocation);
            var settings = Options(chatOptions);
            var input = contextBudget is null ? messages : await contextBudget.Apply(messages, client, settings, token);
            List<ChatResponseUpdate> updates = [];
            await foreach (var update in client.GetStreamingResponseAsync(input, settings, token))
            {
                updates.Add(update);
                yield return update;
            }
            var response = updates.ToChatResponse();
            await Remember(stored, messages.Skip(start).Concat(response.Messages).ToList(), token);
            await AiEvents.Dispatch(new AgentStreamed(invocation, Identity, prompt,
                new AgentResponse(response, ConversationId) { InvocationId = invocation }));
        }
        finally { gate.Release(); }
    }

    CancellationTokenSource? Deadline(CancellationToken token)
    {
        if (Timeout is not { } timeout) return null;
        if (timeout <= TimeSpan.Zero) throw new InvalidOperationException("An agent timeout must be positive.");
        var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        return deadline;
    }

    /// <summary>Applies the agent's provider, model, and tier defaults to options the call left unset.</summary>
    internal AiOptions Defaults(AiOptions? options)
    {
        var result = options ?? new();
        if (result.Provider is null && Providers is { Count: > 0 } providers)
            result = result with
            {
                Provider = providers[0],
                Failover = result.Failover ?? providers.Skip(1).Select(p => new AiProviderChoice(p)).ToList(),
            };
        if (result.Model is null && Model is { } model) result = result with { Model = model };
        if (result.Model is null && result.Tier == AiModelTier.Default) result = result with { Tier = ModelTier };
        return result;
    }

    T? Attribute<T>() where T : Attribute =>
        (T?)System.Attribute.GetCustomAttribute(GetType(), typeof(T), inherit: true);

    IChatClient Client(AiOptions? options, Guid invocation)
    {
        IChatClient client = new FunctionInvokingChatClient(Service.Chat(options))
        {
            MaximumIterationsPerRequest = MaxToolSteps,
            AllowConcurrentInvocation = false,
            FunctionInvoker = async (context, token) =>
            {
                var arguments = AiEvents.Arguments(context.Arguments);
                await AiEvents.Dispatch(new InvokingTool(invocation, Identity, context.Function.Name, arguments));
                var result = await context.Function.InvokeAsync(context.Arguments, token);
                await AiEvents.Dispatch(new ToolInvoked(invocation, Identity, context.Function.Name, arguments, result));
                return result;
            },
        };
        try
        {
            foreach (var middleware in Middleware().Reverse()) client = middleware(client);
            return client;
        }
        catch { client.Dispose(); throw; }
    }

    internal static void ValidateLocalOptions(ChatOptions? options)
    {
        if (options?.ConversationId is not null || options?.ContinuationToken is not null || options?.AllowBackgroundResponses == true)
            throw new NotSupportedException("Agent manages local conversation history and requires a completed response. Use Ai.Chat() for remote conversations, background responses, and continuation tokens.");
    }

    ChatOptions Options(ChatOptions? original)
    {
        ValidateLocalOptions(original);
        var options = original?.Clone() ?? new();
        options.Tools = [.. options.Tools ?? [], .. toolOverride ?? Tools()];
        options.Temperature ??= Temperature;
        options.MaxOutputTokens ??= MaxTokens;
        if (CachePrompt)
        {
            options.AdditionalProperties ??= new();
            options.AdditionalProperties.TryAdd(AiChatOptions.CachePrompt, true);
        }
        return options;
    }

    async Task<(List<ChatMessage> Messages, StoredConversation? Stored, int Start)> Messages(string prompt, List<AIContent> attachments, CancellationToken token)
    {
        var limit = contextLimit ?? MaxConversationTurns;
        if (limit is < 1) throw new InvalidOperationException("MaxConversationTurns must be positive.");
        var stored = ConversationId is { } id ? limit is { } maxTurns
            ? await Conversations.LoadRecent(id, owner!, Identity, maxTurns, token)
            : await Conversations.Load(id, owner!, Identity, token) : null;
        List<ChatMessage> messages = [];
        var instructions = instructionOverride ?? Instructions;
        if (!string.IsNullOrWhiteSpace(instructions)) messages.Add(new(ChatRole.System, instructions));
        messages.AddRange(Context(stored?.Messages ?? history, limit));
        var start = messages.Count;
        messages.Add(new(ChatRole.User, [new TextContent(prompt), .. attachments]));
        return (messages, stored, start);
    }

    internal static IReadOnlyList<ChatMessage> Context(IReadOnlyList<ChatMessage> previous, int? limit)
    {
        var startAt = 0;
        if (limit is { } turns)
        {
            var starts = previous.Select((message, index) => (message, index)).Where(p => p.message.Role == ChatRole.User).ToArray();
            if (starts.Length > turns) startAt = starts[^turns].index;
        }
        // Cut only at user-turn boundaries; never separate a tool result from its call.
        return previous.Where((message, index) => index >= startAt || message.Role == ChatRole.System || message.Role == new ChatRole("developer")).ToList();
    }

    async Task Remember(StoredConversation? stored, IReadOnlyList<ChatMessage> turn, CancellationToken token)
    {
        if (owner is null) return;
        ConversationId = await Conversations.Save(stored, owner, Identity, turn, token);
    }

    string Identity => GetType().FullName!;
    internal static List<AIContent> AttachmentContents(IEnumerable<AIContent>? attachments)
    {
        var contents = attachments?.ToList() ?? [];
        if (contents.Any(content => content is not (DataContent or UriContent or HostedFileContent)))
            throw new ArgumentException("Attachments must be inline data, a URI, or a hosted file.", nameof(attachments));
        return contents;
    }
    internal static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    };
}

/// <summary>Named agents follow the same self-typed pattern as DotBlaze models.</summary>
public class Agent<TAgent>(IAi? ai = null, IConversationStore? conversations = null) : Agent(ai, conversations) where TAgent : Agent<TAgent>
{
    public static TAgent Make(params object[] arguments) => Ai.Agent<TAgent>(arguments);
    public static AiFake Fake(params string[] responses)
    {
        var fake = AiFakes.Install(AiFakes.AgentKey(typeof(TAgent)));
        foreach (var response in responses) fake.Respond(response);
        return fake;
    }

    static AiFake Recorder => AiFakes.Required(AiFakes.AgentKey(typeof(TAgent)));
    public static void AssertPrompted(string prompt) => Recorder.AssertPrompted(prompt);
    public static void AssertPrompted(Func<AgentPrompt, bool> predicate) => Recorder.AssertPrompted(predicate);
    public static void AssertNotPrompted(string prompt) => Recorder.AssertNotPrompted(prompt);
    public static void AssertPromptedTimes(int count) => Recorder.AssertPromptedTimes(count);
    public static void AssertNeverPrompted() => Recorder.AssertNeverPrompted();
}

public sealed record AgentResponse(ChatResponse Response, string? ConversationId)
{
    /// <summary>Correlates this response with its lifecycle events.</summary>
    public Guid InvocationId { get; init; }
    public string Text => Response.Text;
    public UsageDetails? Usage => Response.Usage;
    public override string ToString() => Text;
}

public sealed record StructuredAgentResponse<T>(T Value, AgentResponse Response);
