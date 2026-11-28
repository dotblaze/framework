using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using DotBlaze.ArtificialIntelligence;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using AiImage = DotBlaze.ArtificialIntelligence.Image;

namespace DotBlaze.Tests;

/// <summary>
/// Runs only when DOTBLAZE_LIVE_AI=1 and the provider's key variable are set: these tests call real provider APIs and cost money.
/// </summary>
public sealed class LiveAiFactAttribute : FactAttribute
{
    public LiveAiFactAttribute(string keyVariable)
    {
        if (Environment.GetEnvironmentVariable("DOTBLAZE_LIVE_AI") != "1")
            Skip = "Set DOTBLAZE_LIVE_AI=1 to run live provider tests.";
        else if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(keyVariable)))
            Skip = $"{keyVariable} is not set.";
    }
}

[Collection("database")]
public class AiLiveOpenAiTest
{
    const string Model = "gpt-4.1-mini";

    static Task<TestApp> App() => TestApp.Create(configure: services =>
        new AiServiceProvider().Register(services, new ConfigurationBuilder().Build()));

    public sealed class Calculator
    {
        public int Calls;

        [Description("Multiply two integers and return the product.")]
        public int Multiply([Description("The first integer.")] int a, [Description("The second integer.")] int b)
        {
            Interlocked.Increment(ref Calls);
            return a * b;
        }
    }

    public sealed class MathAgent(Calculator calculator) : Agent<MathAgent>
    {
        public override string Instructions { get; init; } = "Always use the multiply tool for multiplication. Reply with the number only.";
        public override IEnumerable<AITool> Tools() => [AIFunctionFactory.Create(calculator.Multiply, name: "multiply")];
    }

    public sealed record Capital(string Country, string City, [property: Range(1, 100_000_000)] int ApproximatePopulation);

    [LiveAiFact("OPENAI_API_KEY")]
    public async Task Prompt_returns_text_and_usage() => await (await App()).Run(async () =>
    {
        var response = await Ai.Agent("Reply with exactly one word.").Prompt("What color is a clear daytime sky?", provider: "openai", model: Model);
        Assert.Contains("blue", response.Text, StringComparison.OrdinalIgnoreCase);
        Assert.True(response.Usage?.TotalTokenCount > 0);
    });

    [LiveAiFact("OPENAI_API_KEY")]
    public async Task Stream_yields_text_and_collects() => await (await App()).Run(async () =>
    {
        var chunks = 0;
        var text = "";
        await foreach (var update in Ai.Agent("Be brief.").Stream("Count from 1 to 5 separated by spaces.", provider: "openai", model: Model))
        {
            if (!string.IsNullOrEmpty(update.Text)) chunks++;
            text += update.Text;
        }
        Assert.True(chunks > 1, $"expected several chunks, got {chunks}");
        Assert.Contains("1 2 3 4 5", text);
    });

    [LiveAiFact("OPENAI_API_KEY")]
    public async Task Agent_calls_tool_and_uses_its_result() => await (await App()).Run(async () =>
    {
        var calculator = new Calculator();
        var response = await MathAgent.Make(calculator).Prompt("What is 1234 * 5678?", provider: "openai", model: Model);
        Assert.True(calculator.Calls >= 1);
        Assert.Contains("7006652", response.Text.Replace(",", "").Replace(".", ""));
    });

    [LiveAiFact("OPENAI_API_KEY")]
    public async Task Streaming_agent_calls_tool() => await (await App()).Run(async () =>
    {
        var calculator = new Calculator();
        var full = await MathAgent.Make(calculator).Stream("What is 37 * 41?", provider: "openai", model: Model).Collect();
        Assert.True(calculator.Calls >= 1);
        Assert.Contains("1517", full.Text.Replace(",", ""));
    });

    [LiveAiFact("OPENAI_API_KEY")]
    public async Task Structured_output_is_deserialized_and_validated() => await (await App()).Run(async () =>
    {
        var result = await Ai.Agent("You are a geography assistant.").Structured<Capital>("Give the capital of Japan.", provider: "openai", model: Model);
        Assert.Equal("Tokyo", result.Value.City);
        Assert.Contains("Japan", result.Value.Country);
        Assert.InRange(result.Value.ApproximatePopulation, 1_000_000, 100_000_000);
    });

    [LiveAiFact("OPENAI_API_KEY")]
    public async Task Classification_returns_label_and_probabilities() => await (await App()).Run(async () =>
    {
        var label = await Classification.Of("The delivery was fast and the product is excellent!")
            .Labels("positive", "neutral", "negative").Classify(provider: "openai", model: Model);
        Assert.Equal("positive", label);

        var spam = await Classification.Of("CONGRATULATIONS!!! You won $1,000,000. Click here to claim now.")
            .Boolean("Is this spam?", provider: "openai", model: Model);
        Assert.True(spam.Value);
        Assert.InRange(spam.Probabilities.Values.Sum(), 0.99, 1.01);
    });

    [LiveAiFact("OPENAI_API_KEY")]
    public async Task Conversation_is_stored_and_continued() => await (await App()).Run(async () =>
    {
        var first = await Ai.Agent("Be brief.").ForUser("7").Prompt("My favourite fruit is mango. Just acknowledge.", provider: "openai", model: Model);
        Assert.NotNull(first.ConversationId);
        var next = await Ai.Agent("Be brief.").Continue(first.ConversationId!, "7").Prompt("What is my favourite fruit? One word.", provider: "openai", model: Model);
        Assert.Contains("mango", next.Text, StringComparison.OrdinalIgnoreCase);
    });

    [LiveAiFact("OPENAI_API_KEY")]
    public async Task Reasoning_model_answers() => await (await App()).Run(async () =>
    {
        var response = await Ai.Agent("Reply with the number only.").Prompt("What is 17 + 25?", provider: "openai", model: "gpt-5-nano",
            chatOptions: new ChatOptions { Reasoning = new ReasoningOptions { Effort = ReasoningEffort.Low } });
        Assert.Contains("42", response.Text);
    });

    [LiveAiFact("OPENAI_API_KEY")]
    public async Task Embeddings_have_expected_shape_and_similarity() => await (await App()).Run(async () =>
    {
        var result = await Embeddings.For(["The cat sits on the mat.", "A kitten rests on a rug.", "Quarterly tax filing deadlines."])
            .Dimensions(256).Generate(provider: "openai");
        Assert.Equal(3, result.Embeddings.Count);
        Assert.All(result.Embeddings, e => Assert.Equal(256, e.Length));
        static double Cos(float[] a, float[] b) => a.Zip(b, (x, y) => (double)x * y).Sum() /
            (Math.Sqrt(a.Sum(x => (double)x * x)) * Math.Sqrt(b.Sum(x => (double)x * x)));
        Assert.True(Cos(result.Embeddings[0], result.Embeddings[1]) > Cos(result.Embeddings[0], result.Embeddings[2]));
    });

    [LiveAiFact("OPENAI_API_KEY")]
    public async Task Speech_round_trips_through_transcription() => await (await App()).Run(async () =>
    {
        var audio = await Audio.Of("Hello from DotBlaze.").Voice("coral").Format("mp3").Generate(provider: "openai");
        Assert.True(audio.Audio.Length > 1000);
        var transcript = await Transcription.FromBytes(audio.Audio, "hello.mp3").Language("en").Generate(provider: "openai");
        Assert.Contains("hello", transcript.Text, StringComparison.OrdinalIgnoreCase);
    });

    [LiveAiFact("OPENAI_API_KEY")]
    public async Task Image_generation_returns_inline_data() => await (await App()).Run(async () =>
    {
        var image = await AiImage.Of("A simple flat red circle on a white background").Square().Quality("low").Timeout(180).Generate(provider: "openai");
        Assert.NotEmpty(image.FirstImage().Data!);
    });

    [LiveAiFact("OPENAI_API_KEY")]
    public async Task Files_and_vector_store_lifecycle() => await (await App()).Run(async () =>
    {
        var file = await Files.Document.FromString("DotBlaze refund policy: customers may request a refund within 45 days of purchase.")
            .As("refund.txt").Put(provider: "openai");
        var store = await Stores.Create("dotblaze-live-test", provider: "openai");
        try
        {
            await store.Add(file.Id);
            // The Store returned by Create predates Add, so poll fresh status until indexing finishes.
            var status = await Stores.Get(store.Id, provider: "openai");
            for (var i = 0; i < 30 && !status.Ready; i++)
            {
                await Task.Delay(2000);
                status = await Stores.Get(store.Id, provider: "openai");
            }
            Assert.True(status.Ready, $"vector store status: {status.Status}");
            var matches = await status.Search("How many days do I have to request a refund?");
            Assert.True(matches.Any(m => m.Text.Contains("45 days")),
                $"{matches.Count} matches: " + string.Join(" | ", matches.Select(m => $"{m.FileId}/{m.Filename}/{m.Score}: {m.Text}")));
        }
        finally
        {
            await store.Delete();
            await file.Delete();
        }
    });

    [LiveAiFact("OPENAI_API_KEY")]
    public async Task Remote_history_continues_with_previous_response_id() => await (await App()).Run(async () =>
    {
        using var client = Ai.Chat(new AiOptions("openai", Model));
        var first = await client.GetResponseAsync([new(ChatRole.User, "Remember the code word: PELICAN. Just say OK.")], new()
        {
            AdditionalProperties = new() { [OpenAiGateway.StoreResponses] = true },
        });
        Assert.StartsWith("resp_", first.ConversationId);
        var next = await client.GetResponseAsync([new(ChatRole.User, "What was the code word? One word.")], new() { ConversationId = first.ConversationId });
        Assert.Contains("PELICAN", next.Text, StringComparison.OrdinalIgnoreCase);
    });

    [LiveAiFact("OPENAI_API_KEY")]
    public async Task Background_response_is_polled_to_completion() => await (await App()).Run(async () =>
    {
        using var client = Ai.Chat(new AiOptions("openai", Model));
        var pending = await client.GetResponseAsync([new(ChatRole.User, "Say the word 'done'.")], new() { AllowBackgroundResponses = true });
        for (var i = 0; i < 60 && pending.ContinuationToken is { } token; i++)
        {
            await Task.Delay(1000);
            pending = await client.GetResponseAsync([], new() { ContinuationToken = ResponseContinuationToken.FromBytes(token.ToBytes()) });
        }
        Assert.Null(pending.ContinuationToken);
        Assert.Contains("done", pending.Text, StringComparison.OrdinalIgnoreCase);
    });

    [LiveAiFact("OPENAI_API_KEY")]
    public async Task Hosted_web_search_answers() => await (await App()).Run(async () =>
    {
        var response = await Ai.Agent("Answer briefly.").Prompt("Use web search: what is the official website domain of the .NET Foundation?",
            provider: "openai", model: Model, chatOptions: new ChatOptions { Tools = [new HostedWebSearchTool()] });
        Assert.Contains("dotnetfoundation.org", response.Text, StringComparison.OrdinalIgnoreCase);
    });
}
