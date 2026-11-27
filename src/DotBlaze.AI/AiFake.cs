using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace DotBlaze.ArtificialIntelligence;

public sealed record AiCall(string Operation, object Input, AiOptions? Options);
public sealed record AiChatInput(IReadOnlyList<ChatMessage> Messages, ChatOptions? Options);
public sealed record AgentPrompt(string Prompt, Type Agent, AiOptions? Options)
{
    public IReadOnlyList<AIContent> Attachments { get; init; } = [];
}

/// <summary>Strict, async-flow-local through Ai.Fake(). Unscripted requests fail instead of reaching a provider.</summary>
public sealed class AiFake : IAi
{
    readonly object sync = new();
    readonly List<AiCall> calls = [];
    readonly List<AgentPrompt> prompts = [];
    readonly Queue<Func<AiChatInput, ChatResponse>> responses = new();
    readonly Queue<IReadOnlyList<ChatResponseUpdate>> streams = new();
    readonly List<(Type Type, Func<AiRequest, bool> Matches, object? Value)> generated = [];

    public IReadOnlyList<AiCall> Calls { get { lock (sync) return [.. calls]; } }
    public IReadOnlyList<AgentPrompt> Prompts { get { lock (sync) return [.. prompts]; } }

    internal void RecordPrompt(AgentPrompt prompt) { lock (sync) prompts.Add(prompt); }

    public void AssertPrompted(string prompt) => AssertPrompted(p => p.Prompt == prompt);
    public void AssertPrompted(Func<AgentPrompt, bool> predicate)
    {
        if (!Prompts.Any(predicate)) throw new InvalidOperationException("The expected agent prompt was not received.");
    }

    public void AssertNotPrompted(string prompt)
    {
        if (Prompts.Any(p => p.Prompt == prompt)) throw new InvalidOperationException($"The agent received the unexpected prompt '{prompt}'.");
    }

    public void AssertPromptedTimes(int count)
    {
        if (Prompts.Count != count) throw new InvalidOperationException($"Expected {count} agent prompts, received {Prompts.Count}.");
    }

    public void AssertNeverPrompted() => AssertPromptedTimes(0);

    public AiFake Respond(string text) => Respond(new ChatResponse(new ChatMessage(ChatRole.Assistant, text)));
    public AiFake Respond(ChatResponse response) => Respond(_ => response);
    public AiFake Respond(Func<AiChatInput, ChatResponse> response) { lock (sync) responses.Enqueue(response); return this; }
    public AiFake RespondStream(params ChatResponseUpdate[] updates) { lock (sync) streams.Enqueue(updates); return this; }

    public AiFake Respond<T>(T value, Func<AiRequest<T>, bool>? when = null)
    {
        lock (sync) generated.Add((typeof(T), request => request is AiRequest<T> typed && (when?.Invoke(typed) ?? true), value));
        return this;
    }

    public IChatClient Chat(AiOptions? options = null) => new FakeChatClient(this, options);

    public Task<AiResult<T>> Generate<T>(AiRequest<T> request, AiOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        request.Validate();
        lock (sync)
        {
            calls.Add(new(request.Operation, request, options));
            var index = generated.FindIndex(r => r.Type == typeof(T) && r.Matches(request));
            if (index < 0) throw new InvalidOperationException($"No fake response was configured for {request.GetType().Name}.");
            var value = generated[index].Value;
            generated.RemoveAt(index);
            return Task.FromResult(new AiResult<T>((T)value!, options?.Provider ?? "fake", options?.Model));
        }
    }

    public void AssertCalled(string operation, Func<AiCall, bool>? predicate = null)
    {
        if (!Calls.Any(c => c.Operation == operation && (predicate?.Invoke(c) ?? true)))
            throw new InvalidOperationException($"AI operation '{operation}' was not called.");
    }

    public void AssertNotCalled(string operation, Func<AiCall, bool>? predicate = null)
    {
        if (Calls.Any(c => c.Operation == operation && (predicate?.Invoke(c) ?? true)))
            throw new InvalidOperationException($"AI operation '{operation}' was called.");
    }

    public void AssertNothingCalled()
    {
        if (Calls.Count != 0) throw new InvalidOperationException($"Expected no AI calls, but received {Calls.Count}.");
    }

    sealed class FakeChatClient(AiFake fake, AiOptions? choices) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var input = new AiChatInput(messages.ToList(), options?.Clone());
            Func<AiChatInput, ChatResponse> respond;
            lock (fake.sync)
            {
                fake.calls.Add(new("text", input, choices));
                if (!fake.responses.TryDequeue(out respond!)) throw new InvalidOperationException("No fake chat response was configured.");
            }
            return Task.FromResult(respond(input));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<ChatResponseUpdate> updates;
            lock (fake.sync)
            {
                var input = new AiChatInput(messages.ToList(), options?.Clone());
                fake.calls.Add(new("stream", input, choices));
                if (!fake.streams.TryDequeue(out updates!))
                {
                    if (!fake.responses.TryDequeue(out var respond)) throw new InvalidOperationException("No fake stream response was configured.");
                    updates = respond(input).ToChatResponseUpdates();
                }
            }
            foreach (var update in updates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return update;
            }
            await Task.CompletedTask;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
        public void Dispose() { }
    }
}
