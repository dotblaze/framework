using System.ComponentModel;
using DotBlaze.ArtificialIntelligence;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using AiImage = DotBlaze.ArtificialIntelligence.Image;

namespace DotBlaze.Tests;

/// <summary>
/// Live tests against the native Gemini API. Run with DOTBLAZE_LIVE_AI=1 and GEMINI_API_KEY. Image generation and Google Search
/// grounding need a paid (billing-enabled) key; the free tier allows 0 requests for them.
/// </summary>
[Collection("database")]
public class AiLiveGeminiTest
{
    const string Key = "GEMINI_API_KEY";
    // Free-tier quotas are per model per day: point DOTBLAZE_LIVE_GEMINI_MODEL at another model when one is spent.
    static readonly string Model = Environment.GetEnvironmentVariable("DOTBLAZE_LIVE_GEMINI_MODEL") ?? "gemini-3.5-flash";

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

    public sealed record Capital(string Country, string City, int ApproximatePopulation);

    [LiveAiFact(Key)]
    public async Task Prompt_returns_text_and_usage() => await (await App()).Run(async () =>
    {
        var response = await Ai.Agent("Reply with exactly one word.").Prompt("What color is a clear daytime sky?", provider: "gemini", model: Model);
        Assert.Contains("blue", response.Text, StringComparison.OrdinalIgnoreCase);
        Assert.True(response.Usage?.TotalTokenCount > 0);
    });

    [LiveAiFact(Key)]
    public async Task Default_model_answers() => await (await App()).Run(async () =>
    {
        var response = await Ai.Agent("Reply with the number only.").Prompt("What is 2 + 3?", provider: "gemini");
        Assert.Contains("5", response.Text);
    });

    [LiveAiFact(Key)]
    public async Task Stream_yields_text_and_collects() => await (await App()).Run(async () =>
    {
        var text = "";
        await foreach (var update in Ai.Agent("Be brief.").Stream("Count from 1 to 10 separated by spaces.", provider: "gemini", model: Model))
            text += update.Text;
        Assert.Contains("1 2 3 4 5 6 7 8 9 10", text);
    });

    [LiveAiFact(Key)]
    public async Task Agent_calls_tool_and_uses_its_result() => await (await App()).Run(async () =>
    {
        var calculator = new Calculator();
        var response = await MathAgent.Make(calculator).Prompt("What is 1234 * 5678?", provider: "gemini", model: Model);
        Assert.True(calculator.Calls >= 1);
        Assert.Contains("7006652", response.Text.Replace(",", "").Replace(".", ""));
    });

    [LiveAiFact(Key)]
    public async Task Streaming_agent_calls_tool() => await (await App()).Run(async () =>
    {
        var calculator = new Calculator();
        var full = await MathAgent.Make(calculator).Stream("What is 37 * 41?", provider: "gemini", model: Model).Collect();
        Assert.True(calculator.Calls >= 1);
        Assert.Contains("1517", full.Text.Replace(",", ""));
    });

    [LiveAiFact(Key)]
    public async Task Gemini_3_tool_calls_keep_thought_signatures() => await (await App()).Run(async () =>
    {
        // Gemini 3 rejects a follow-up tool step whose function call lost its thought signature.
        var calculator = new Calculator();
        var response = await MathAgent.Make(calculator).Prompt("What is 1234 * 5678? Then multiply that result by 2.",
            provider: "gemini", model: "gemini-3-flash-preview");
        Assert.True(calculator.Calls >= 2);
        Assert.Contains("14013304", response.Text.Replace(",", "").Replace(".", ""));
    });

    [LiveAiFact(Key)]
    public async Task Structured_output_is_deserialized() => await (await App()).Run(async () =>
    {
        var result = await Ai.Agent("You are a geography assistant.").Structured<Capital>("Give the capital of Japan.", provider: "gemini", model: Model);
        Assert.Equal("Tokyo", result.Value.City);
        Assert.Contains("Japan", result.Value.Country);
        Assert.InRange(result.Value.ApproximatePopulation, 1_000_000, 100_000_000);
    });

    [LiveAiFact(Key)]
    public async Task Classification_returns_label_and_probabilities() => await (await App()).Run(async () =>
    {
        var label = await Classification.Of("The delivery was fast and the product is excellent!")
            .Labels("positive", "neutral", "negative").Classify(provider: "gemini", model: Model);
        Assert.Equal("positive", label);

        var spam = await Classification.Of("CONGRATULATIONS!!! You won $1,000,000. Click here to claim now.")
            .Boolean("Is this spam?", provider: "gemini", model: Model);
        Assert.True(spam.Value);
        Assert.InRange(spam.Probabilities.Values.Sum(), 0.99, 1.01);
    });

    [LiveAiFact(Key)]
    public async Task Conversation_is_stored_and_continued() => await (await App()).Run(async () =>
    {
        var first = await Ai.Agent("Be brief.").ForUser("7").Prompt("My favourite fruit is mango. Just acknowledge.", provider: "gemini", model: Model);
        var next = await Ai.Agent("Be brief.").Continue(first.ConversationId!, "7").Prompt("What is my favourite fruit? One word.", provider: "gemini", model: Model);
        Assert.Contains("mango", next.Text, StringComparison.OrdinalIgnoreCase);
    });

    [LiveAiFact(Key)]
    public async Task Thinking_controls_are_accepted() => await (await App()).Run(async () =>
    {
        var low = new ChatOptions { Reasoning = new ReasoningOptions { Effort = ReasoningEffort.Low, Output = ReasoningOutput.Summary } };
        var flash = await Ai.Agent("Reply with the number only.").Prompt("What is 17 + 25?", provider: "gemini", model: Model, chatOptions: low);
        Assert.Contains("42", flash.Text);
        var three = await Ai.Agent("Reply with the number only.").Prompt("What is 17 + 25?", provider: "gemini", model: "gemini-3.1-flash-lite", chatOptions: low);
        Assert.Contains("42", three.Text);
    });

    [LiveAiFact(Key)]
    public async Task Image_input_is_understood() => await (await App()).Run(async () =>
    {
        // A 2x2 solid red PNG.
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAFklEQVR4nGP8z8DAwMDAxMDAwMDAAAANHQEDasKb6QAAAABJRU5ErkJggg==");
        var response = await Ai.Agent("Answer with one word.").Prompt("What color is this image?", provider: "gemini", model: Model,
            attachments: [new DataContent(png, "image/png")]);
        Assert.Contains("red", response.Text, StringComparison.OrdinalIgnoreCase);
    });

    [LiveAiFact(Key)]
    public async Task Hosted_google_search_answers() => await (await App()).Run(async () =>
    {
        var response = await Ai.Agent("Answer briefly.").Prompt("Use Google Search: what is the official website domain of the .NET Foundation?",
            provider: "gemini", model: Model, chatOptions: new ChatOptions { Tools = [new HostedWebSearchTool()] });
        Assert.Contains("dotnetfoundation.org", response.Text, StringComparison.OrdinalIgnoreCase);
    });

    [LiveAiFact(Key)]
    public async Task Hosted_code_execution_runs() => await (await App()).Run(async () =>
    {
        var response = await Ai.Agent("Use code execution to compute answers. Reply with the number only.").Prompt("What is the sum of the first 100 prime numbers?",
            provider: "gemini", model: Model, chatOptions: new ChatOptions { Tools = [new HostedCodeInterpreterTool()] });
        Assert.Contains("24133", response.Text.Replace(",", ""));
    });

    [LiveAiFact(Key)]
    public async Task Embeddings_text_and_multimodal() => await (await App()).Run(async () =>
    {
        var result = await Embeddings.For(["The cat sits on the mat.", "A kitten rests on a rug.", "Quarterly tax filing deadlines."])
            .Dimensions(768).Generate(provider: "gemini");
        Assert.Equal(3, result.Embeddings.Count);
        Assert.All(result.Embeddings, e => Assert.Equal(768, e.Length));
        static double Cos(float[] a, float[] b) => a.Zip(b, (x, y) => (double)x * y).Sum() /
            (Math.Sqrt(a.Sum(x => (double)x * x)) * Math.Sqrt(b.Sum(x => (double)x * x)));
        Assert.True(Cos(result.Embeddings[0], result.Embeddings[1]) > Cos(result.Embeddings[0], result.Embeddings[2]));

        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAFklEQVR4nGP8z8DAwMDAxMDAwMDAAAANHQEDasKb6QAAAABJRU5ErkJggg==");
        var multimodal = await Embeddings.ForContent(new TextContent("A red square"), new DataContent(png, "image/png"))
            .Dimensions(768).Generate(provider: "gemini");
        Assert.Equal(768, Assert.Single(multimodal.Embeddings).Length);
    });

    [LiveAiFact(Key)]
    public async Task Speech_round_trips_through_transcription() => await (await App()).Run(async () =>
    {
        var audio = await Audio.Of("Hello from DotBlaze.").Format("wav").Generate(provider: "gemini");
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(audio.Audio, 0, 4));
        var transcript = await Transcription.FromBytes(audio.Audio, "hello.wav").Generate(provider: "gemini");
        Assert.Contains("hello", transcript.Text, StringComparison.OrdinalIgnoreCase);
    });

    [LiveAiFact(Key)]
    public async Task Speech_from_a_WAV_returning_TTS_model() => await (await App()).Run(async () =>
    {
        var wav = await Audio.Of("Good morning from DotBlaze.").Voice("Kore").Format("wav").Generate(provider: "gemini", model: "gemini-3.8-flash-tts");
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav.Audio, 0, 4));
        var transcript = await Transcription.FromBytes(wav.Audio, "morning.wav").Generate(provider: "gemini", model: "gemini-3.5-transcribe");
        Assert.Contains("morning", transcript.Text, StringComparison.OrdinalIgnoreCase);
    });

    [LiveAiFact(Key)]
    public async Task Image_generation_and_editing() => await (await App()).Run(async () =>
    {
        var image = await AiImage.Of("A simple flat red circle on a white background").Square().Timeout(180).Generate(provider: "gemini");
        var generated = image.FirstImage();
        Assert.NotEmpty(generated.Data!);
        var edited = await AiImage.Of("Make the circle blue.").Attachments(new DataContent(generated.Data!, generated.MediaType ?? "image/png"))
            .Timeout(180).Generate(provider: "gemini");
        Assert.NotEmpty(edited.FirstImage().Data!);
    });

    [LiveAiFact(Key)]
    public async Task Files_and_file_search_store() => await (await App()).Run(async () =>
    {
        var file = await Files.Document.FromString("DotBlaze refund policy: customers may request a refund within 45 days of purchase.")
            .As("refund.txt").Put(provider: "gemini");
        var store = await Stores.Create("dotblaze-live-test", provider: "gemini");
        try
        {
            Assert.StartsWith("fileSearchStores/", store.Id);
            var fetched = await Files.Document.FromId(file.Id).Get(provider: "gemini");
            Assert.Equal(file.Id, fetched.Id);
            await store.Add(file.Id);
            var status = await Stores.Get(store.Id, provider: "gemini");
            for (var i = 0; i < 30 && !status.Ready; i++)
            {
                await Task.Delay(2000);
                status = await Stores.Get(store.Id, provider: "gemini");
            }
            Assert.True(status.Ready, $"store status: {status.Status}");
            // Import is asynchronous; ask until the document is searchable.
            AgentResponse? answer = null;
            for (var i = 0; i < 10; i++)
            {
                answer = await Ai.Agent("Answer from the file search results only.").Prompt("How many days do customers have to request a refund?",
                    provider: "gemini", model: Model,
                    chatOptions: new ChatOptions { Tools = [new HostedFileSearchTool { Inputs = [new HostedVectorStoreContent(store.Id)] }] });
                if (answer.Text.Contains("45")) break;
                await Task.Delay(3000);
            }
            Assert.Contains("45", answer!.Text);
        }
        finally
        {
            await store.Delete();
            await file.Delete();
        }
    });
}
