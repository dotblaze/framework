namespace DotBlaze.ArtificialIntelligence;

internal sealed class MakeAgentCommand : GeneratorCommand
{
    public override string Signature => "make:agent {name} {--structured} {--f|force}";
    public override string Description => "Create an AI agent";
    public override Task<int> Handle() => Generate("app/Ai/Agents", "Ai.Agents", Render);

    string Render(string ns, string name)
    {
        if (Flag("structured"))
            return $$"""
                using System.ComponentModel;
                using DotBlaze.ArtificialIntelligence;

                namespace {{ns}};

                public sealed class {{name}} : Agent<{{name}}>
                {
                    public override string Instructions { get; init; } = "You are a helpful assistant.";

                    /// <summary>The structured output. Its JSON Schema is sent to the provider.</summary>
                    public sealed record Result(
                        [property: Description("A concise answer.")] string Answer,
                        [property: Description("A score from 1 to 10.")] int Score);

                    public async Task<Result> Ask(string prompt, CancellationToken cancellationToken = default) =>
                        (await Structured<Result>(prompt, cancellationToken: cancellationToken)).Value;
                }

                """;
        return $$"""
            using DotBlaze.ArtificialIntelligence;

            namespace {{ns}};

            public sealed class {{name}} : Agent<{{name}}>
            {
                public override string Instructions { get; init; } = "You are a helpful assistant.";
            }

            """;
    }
}

internal sealed class MakeAgentMiddlewareCommand : GeneratorCommand
{
    public override string Signature => "make:agent-middleware {name} {--f|force}";
    public override string Description => "Create AI agent middleware";
    public override Task<int> Handle() => Generate("app/Ai/Middleware", "Ai.Middleware", Render);

    string Render(string ns, string name)
    {
        return $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.Extensions.AI;

            namespace {{ns}};

            /// <summary>Wraps an agent's tool loop. Return it from Agent.Middleware(): inner => new {{name}}(inner).</summary>
            public sealed class {{name}}(IChatClient inner) : DelegatingChatClient(inner)
            {
                public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
                    ChatOptions? options = null, CancellationToken cancellationToken = default)
                {
                    // Before the agent runs.
                    var response = await base.GetResponseAsync(messages, options, cancellationToken);
                    // After the agent responds.
                    return response;
                }

                public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
                    ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
                {
                    await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken))
                        yield return update;
                }
            }

            """;
    }
}

internal sealed class MakeToolCommand : GeneratorCommand
{
    public override string Signature => "make:tool {name} {--f|force}";
    public override string Description => "Create an AI function tool";
    public override Task<int> Handle() => Generate("app/Ai/Tools", "Ai.Tools", Render);

    string Render(string ns, string name)
    {
        return $$"""
            using System.ComponentModel;

            namespace {{ns}};

            public sealed class {{name}}
            {
                [Description("Describe what this tool does.")]
                public string Handle([Description("The input to process.")] string input)
                {
                    ArgumentException.ThrowIfNullOrWhiteSpace(input);
                    return input;
                }
            }

            """;
    }
}
