using System.ComponentModel.DataAnnotations;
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
    public virtual string Instructions { get; init; } = "";
    public virtual IEnumerable<AITool> Tools() => tools;
    public virtual int MaxToolSteps => 10;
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
        IEnumerable<AIContent>? attachments = null) =>
        Queued(prompt, AiOptions.Resolve(options, provider, model), null, attachments).Dispatch();

    public PendingDispatch BroadcastOnQueue(string prompt, Channel channel, string? provider = null, string? model = null, AiOptions? options = null,
        IEnumerable<AIContent>? attachments = null) =>
        Queued(prompt, AiOptions.Resolve(options, provider, model), channel.FullName, attachments).Dispatch();

    QueuedAgent Queued(string prompt, AiOptions options, string? channel, IEnumerable<AIContent>? attachments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        if (tools.Count > 0 || toolOverride is not null)
            throw new InvalidOperationException("Queued tools must be declared by the agent's Tools() method so the worker can recreate them.");
        return new()
        {
            AgentType = GetType().AssemblyQualifiedName!, Prompt = prompt, Options = options,
            Owner = owner, ConversationId = ConversationId, BroadcastChannel = channel,
            Instructions = instructionOverride ?? Instructions, Messages = [.. history],
            Attachments = AttachmentContents(attachments), ContextLimit = contextLimit,
        };
    }

    public Task<AgentResponse> Prompt(string prompt, AiOptions? options = null, ChatOptions? chatOptions = null,
        CancellationToken cancellationToken = default, string? provider = null, string? model = null, IEnumerable<AIContent>? attachments = null) =>
        PromptCore(prompt, AiOptions.Resolve(options, provider, model), chatOptions, null, cancellationToken, attachments);

    async Task<AgentResponse> PromptCore(string prompt, AiOptions? options, ChatOptions? chatOptions,
        Action<ChatResponse>? validate, CancellationToken cancellationToken, IEnumerable<AIContent>? attachments = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        await gate.WaitAsync(cancellationToken);
        try
        {
            var content = AttachmentContents(attachments);
            (Service as AiFake)?.RecordPrompt(new(prompt, GetType(), options) { Attachments = content });
            var (messages, stored, start) = await Messages(prompt, content, cancellationToken);
            using var client = Client(options);
            var response = await client.GetResponseAsync(messages, Options(chatOptions), cancellationToken);
            validate?.Invoke(response);
            await Remember(stored, messages.Skip(start).Concat(response.Messages).ToList(), cancellationToken);
            return new(response, ConversationId);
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
            System.ComponentModel.DataAnnotations.Validator.ValidateObject(value, new ValidationContext(value), validateAllProperties: true);
        }, cancellationToken, attachments);
        return new(value!, response);
    }

    /// <summary>Classification uses a constrained JSON schema and verifies the returned label.</summary>
    public async Task<string> Classify(string text, IReadOnlyList<string> labels, AiOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentNullException.ThrowIfNull(labels);
        if (labels.Count == 0 || labels.Any(string.IsNullOrWhiteSpace) || labels.Distinct(StringComparer.Ordinal).Count() != labels.Count)
            throw new ArgumentException("Provide distinct, non-empty labels.", nameof(labels));
        var schema = JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties = new { label = new { type = "string", @enum = labels } },
            required = new[] { "label" },
            additionalProperties = false,
        });
        string? label = null;
        await PromptCore("Classify the following input using exactly one allowed label.\n\n" + text, options,
            new ChatOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema(schema, "classification") }, result =>
            {
                using var json = JsonDocument.Parse(result.Text);
                label = json.RootElement.GetProperty("label").GetString();
                if (label is null || !labels.Contains(label, StringComparer.Ordinal))
                    throw new JsonException("The model returned a label outside the allowed set.");
            }, cancellationToken);
        return label!;
    }

    public async IAsyncEnumerable<ChatResponseUpdate> Stream(string prompt, AiOptions? options = null, ChatOptions? chatOptions = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default, string? provider = null, string? model = null,
        IEnumerable<AIContent>? attachments = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        await gate.WaitAsync(cancellationToken);
        try
        {
            options = AiOptions.Resolve(options, provider, model);
            var content = AttachmentContents(attachments);
            (Service as AiFake)?.RecordPrompt(new(prompt, GetType(), options) { Attachments = content });
            var (messages, stored, start) = await Messages(prompt, content, cancellationToken);
            using var client = Client(options);
            List<ChatResponseUpdate> updates = [];
            await foreach (var update in client.GetStreamingResponseAsync(messages, Options(chatOptions), cancellationToken))
            {
                updates.Add(update);
                yield return update;
            }
            var response = updates.ToChatResponse();
            await Remember(stored, messages.Skip(start).Concat(response.Messages).ToList(), cancellationToken);
        }
        finally { gate.Release(); }
    }

    IChatClient Client(AiOptions? options)
    {
        IChatClient client = new FunctionInvokingChatClient(Service.Chat(options))
        {
            MaximumIterationsPerRequest = MaxToolSteps,
            AllowConcurrentInvocation = false,
        };
        try
        {
            foreach (var middleware in Middleware().Reverse()) client = middleware(client);
            return client;
        }
        catch { client.Dispose(); throw; }
    }

    ChatOptions Options(ChatOptions? original)
    {
        var options = original?.Clone() ?? new();
        options.Tools = [.. options.Tools ?? [], .. toolOverride ?? Tools()];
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
    public string Text => Response.Text;
    public UsageDetails? Usage => Response.Usage;
    public override string ToString() => Text;
}

public sealed record StructuredAgentResponse<T>(T Value, AgentResponse Response);
