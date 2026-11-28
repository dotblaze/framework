using System.Text;
using DotBlaze.ArtificialIntelligence;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using AiImage = DotBlaze.ArtificialIntelligence.Image;

namespace DotBlaze.Tests;

[Collection("database")]
public class AiFluentTest
{
    static Task<TestApp> App() => TestApp.Create(configure: services =>
        new AiServiceProvider().Register(services, new ConfigurationBuilder().Build()));

    public sealed class SalesCoach : Agent<SalesCoach>
    {
        public override string Instructions { get; init; } = "You are a sales coach.";
        public override IEnumerable<AITool> Tools() => [AIFunctionFactory.Create(() => "original", "original")];
    }

    public sealed class SupportAgent : Agent<SupportAgent>;
    public sealed class PersonalCoach(string name) : Agent<PersonalCoach>
    {
        public string Name => name;
    }

    [Fact]
    public async Task Named_agents_use_Make_or_new_and_keep_fakes_separate()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var coach = SalesCoach.Fake("first", "second");
            SupportAgent.Fake("support");
            PersonalCoach.Fake("personal");
            Assert.Equal("first", (await SalesCoach.Make().Prompt("sell", provider: "local", model: "coach-model")).Text);
            Assert.Equal("support", (await new SupportAgent().Prompt("help")).Text);
            Assert.Equal("second", (await new SalesCoach().Prompt("follow up")).Text);
            Assert.Equal("Ada", PersonalCoach.Make("Ada").Name);
            SalesCoach.AssertPrompted("sell");
            SalesCoach.AssertPrompted(p => p.Options?.Provider == "local" && p.Options.Model == "coach-model");
            SalesCoach.AssertPromptedTimes(2);
            SalesCoach.AssertNotPrompted("help");
            SupportAgent.AssertPromptedTimes(1);
            PersonalCoach.AssertNeverPrompted();
            Assert.Equal("You are a sales coach.", ((AiChatInput)coach.Calls[0].Input).Messages.First().Text);
        });
    }

    [Fact]
    public async Task WithTools_replaces_declared_tools_and_prompt_assertions_count_runs_not_tool_steps()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var fake = SalesCoach.Fake();
            fake.Respond(new ChatResponse(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("call-1", "replacement")])));
            fake.Respond("done");
            var invoked = 0;
            await SalesCoach.Make().WithTools([AIFunctionFactory.Create(() => ++invoked, "replacement")]).Prompt("work");
            Assert.Equal(1, invoked);
            Assert.Equal("replacement", Assert.Single(((AiChatInput)fake.Calls[0].Input).Options!.Tools!).Name);
            Assert.Equal(2, fake.Calls.Count);
            SalesCoach.AssertPromptedTimes(1);
        });
    }

    [Fact]
    public async Task Fluent_generators_route_options_preserve_response_data_and_store_outputs()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var chat = Ai.Fake("chat still works");
            var images = AiImage.Fake([1, 2, 3]);
            Audio.Fake([4, 5]);
            Embeddings.Fake((IReadOnlyList<float[]>)[new float[] { .1f, .2f }]);
            Reranking.Fake((IReadOnlyList<RankedDocument>)[new(1, "relevant", .9)]);
            var disk = Storage.Fake();
            var image = await AiImage.Of("sunrise").Landscape().Quality("high").Timeout(5).Generate(provider: "openai", model: "image-model");
            Assert.Equal(new byte[] { 1, 2, 3 }, image.FirstImage().Data);
            Assert.Equal("sunrise.png", await image.StoreAs("sunrise.png"));
            Assert.True(await disk.Exists("sunrise.png"));
            AiImage.AssertGenerated(p => p.Size == "1536x1024" && p.Quality == "high" && p.Prompt == "sunrise");
            Assert.Equal("image-model", Assert.Single(images.Calls).Options!.Model);

            var audio = await Audio.Of("hello").Voice("coral").Format("wav").Instructions("Speak softly.").Generate();
            Assert.Equal(new byte[] { 4, 5 }, audio.Audio);
            Assert.EndsWith(".wav", await audio.Store());
            Audio.AssertGenerated(p => p.Voice == "coral" && p.Instructions == "Speak softly.");
            var vectors = await Embeddings.For(["hello"]).Dimensions(2).Generate();
            Assert.Equal(.2f, vectors.Embeddings[0][1]);
            Embeddings.AssertGenerated(p => p.Dimensions == 2);
            var ranked = await Reranking.Of(["other", "relevant"]).Limit(1).Rerank("question", provider: "cohere");
            Assert.Equal("relevant", ranked.First().Document);
            Reranking.AssertReranked(p => p.Top == 1 && p.Query == "question");
            Assert.Equal("chat still works", (await Ai.Agent().Prompt("hi")).Text);
            Assert.Single(chat.Calls);
        });
    }

    [Fact]
    public async Task File_sources_are_read_when_executed_and_classification_has_its_own_fake()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var disk = Storage.Fake();
            var source = Transcription.FromStorage("meeting.wav").Language("en");
            await disk.Put("meeting.wav", new byte[] { 1, 2 });
            Transcription.Fake("hello", "uploaded", "local");
            Assert.Equal("hello", (await source.Generate()).Text);
            Transcription.AssertGenerated(p => p.Language == "en" && p.Data.SequenceEqual(new byte[] { 1, 2 }));
            using var uploadStream = new MemoryStream([3, 4]);
            var upload = new Microsoft.AspNetCore.Http.FormFile(uploadStream, 0, 2, "audio", "voice.mp3");
            Assert.Equal("uploaded", (await Transcription.FromUpload(upload).Generate()).Text);
            Assert.Equal("local", (await Transcription.FromPath(disk.PathOf("meeting.wav")).Generate()).Text);

            Ai.Fake("ordinary chat");
            Classification.Fake("positive");
            Assert.Equal("positive", await Classification.Of("excellent").Labels("positive", "negative").Classify(provider: "local"));
            Classification.AssertClassified(p => p.Prompt.Contains("excellent") && p.Options?.Provider == "local");
            Assert.Equal("ordinary chat", (await Ai.Agent().Prompt("plain")).Text);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task File_provider_options_preserve_Purpose_and_flow_through_Put(bool purposeFirst)
    {
        var app = await App();
        await app.Run(async () =>
        {
            var fake = Files.Fake();
            fake.Respond(new AiFile("f", "training.jsonl", 5, "fine-tune"));
            var options = new Dictionary<string, object?> { ["purpose"] = "fine-tune" };
            var document = Files.Document.FromString("hello").As("training.jsonl");
            if (purposeFirst) document.Purpose("assistants");
            document.WithProviderOptions(options);
            if (!purposeFirst) document.Purpose("assistants");
            options["purpose"] = "changed";
            await document.Put(provider: "openai");
            Files.AssertStored(r => r.Purpose == "assistants" && Equals(r.ProviderOptions["purpose"], "fine-tune")
                && r.Filename == "training.jsonl" && Encoding.UTF8.GetString(r.Data) == "hello");
            Assert.Equal("openai", Assert.Single(fake.Calls).Options!.Provider);
            Assert.Throws<ArgumentNullException>(() => document.WithProviderOptions(null!));
        });
    }

    [Fact]
    public async Task Stores_pin_file_operations_to_their_provider_and_keep_delete_optional()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var stores = Stores.Fake();
            var files = Files.Fake();
            stores.Respond(new AiVectorStore("store-1", "Knowledge", "completed"));
            stores.Respond(new VectorStoreFile("file-1", "in_progress"));
            stores.Respond(true, r => r is RemoveVectorStoreFile);
            stores.Respond(true, r => r is DeleteVectorStore);
            files.Respond(new AiFile("file-1", "notes.txt", 5, "assistants"));
            files.Respond(true, r => r is DeleteAiFile);
            var store = await Stores.Create("Knowledge", provider: "archive");
            Assert.True(store.Ready);
            await store.Add(Files.Document.FromString("hello").As("notes.txt"));
            Files.AssertStored(r => r.Filename == "notes.txt" && Encoding.UTF8.GetString(r.Data) == "hello");
            store.AssertAdded("file-1");
            Assert.True(await store.Remove("file-1"));
            Files.AssertNotDeleted("file-1");
            Assert.True(await store.Delete());
            Stores.AssertCreated("Knowledge");
            Stores.AssertDeleted("store-1");
            Assert.All(files.Calls.Concat(stores.Calls), call => Assert.Equal("archive", call.Options!.Provider));

            files.Respond(new AiFile("file-2", "next.txt", 4, "assistants"));
            var stored = await Files.Document.FromId("file-2").Get(provider: "archive");
            Assert.True(await stored.Delete());
            Files.AssertDeleted("file-2");
        });
    }

    [Fact]
    public async Task Queue_helpers_preserve_instructions_history_and_conversation_owner()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var fake = SalesCoach.Fake("queued");
            var events = Event.Fake();
            await SalesCoach.Make().WithInstructions("custom instructions")
                .WithMessages([new(ChatRole.User, "earlier"), new(ChatRole.Assistant, "answer")])
                .Queue("follow up", provider: "local").OnConnection("sync");
            var input = (AiChatInput)Assert.Single(fake.Calls).Input;
            Assert.Equal("custom instructions", input.Messages[0].Text);
            Assert.Equal("earlier", input.Messages[1].Text);
            events.AssertDispatched<AgentCompleted>(e => e.Response.Text == "queued");

            var queue = Queue.Fake();
            await SalesCoach.Make().ContinueOrStart(null, "2")
                .BroadcastOnQueue("review", new PrivateChannel("users.2")).OnQueue("ai");
            queue.AssertPushedOn<QueuedAgent>("ai", job => job.Owner == "2"
                && job.BroadcastChannel == "private-users.2" && job.AgentType == typeof(SalesCoach).AssemblyQualifiedName);
            Assert.Throws<InvalidOperationException>(() => SalesCoach.Make().WithTools([]).Queue("lost tools"));
        });
    }

    [Fact]
    public async Task Scoped_fakes_remain_strict_and_do_not_leak_to_parent_flows()
    {
        AiImage.Fake([1]);
        await Task.Run(async () =>
        {
            AiImage.Fake([2]);
            Assert.Equal(new byte[] { 2 }, (await AiImage.Of("child").Generate()).FirstImage().Data);
        });
        Assert.Equal(new byte[] { 1 }, (await AiImage.Of("parent").Generate()).FirstImage().Data);
        await Assert.ThrowsAsync<InvalidOperationException>(() => AiImage.Of("unscripted").Generate());
        AiImage.AssertNotGenerated(p => p.Prompt == "child");
        await Assert.ThrowsAsync<ArgumentException>(() => AiImage.Of("invalid").Quality("unknown").Generate());
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Transcription.FromPath("missing.wav").Generate(cancellationToken: canceled.Token));
    }

    [Fact]
    public async Task Fluent_media_extensions_keep_attachments_segments_embedding_groups_and_metadata()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var photo = new DataContent(new byte[] { 1, 2 }, "image/png");
            AiImage.Fake([3, 4]);
            await AiImage.Of("edit").Attachments(photo).Generate();
            AiImage.AssertGenerated(r => r.Attachments.Count == 1 && r.Attachments[0] == photo);
            var transcript = Transcription.Fake();
            transcript.Respond(new DiarizedTranscript("hello", [new("A", "hello", 0, 1)]));
            var spoken = await Transcription.FromBytes([1, 2], "meeting.wav").Diarize().Generate();
            Assert.Equal("hello", spoken.Text);
            Assert.Equal("A", Assert.Single(spoken.Segments).Speaker);
            Embeddings.Fake((IReadOnlyList<float[]>)[new float[] { .1f, .2f }]);
            await Embeddings.ForContent(new TextContent("photo"), photo).Dimensions(2).Cache(TimeSpan.FromMinutes(1)).Generate();
            Embeddings.AssertGenerated(r => r.ContentInputs!.Count == 1 && r.ContentInputs[0].Count == 2 && r.CacheDuration == TimeSpan.FromMinutes(1));
            var stores = Stores.Fake();
            stores.Respond(new AiVectorStore("s", "Knowledge", "completed"));
            stores.Respond(new VectorStoreFile("f", "completed"));
            stores.Respond<IReadOnlyList<VectorSearchResult>>([]);
            var store = await Stores.Create("Knowledge", provider: "archive");
            await store.Add(Files.Document.FromId("f"), attributes: new Dictionary<string, object> { ["tenant"] = "a" });
            await store.Search("q", filter: new("tenant", "a"));
            stores.AssertCalled("vector_stores", c => c.Input is AddVectorStoreFile { Attributes: not null } r && (string)r.Attributes["tenant"] == "a");
            stores.AssertCalled("vector_stores", c => c.Input is SearchVectorStore { Filter.Key: "tenant" });
        });
    }

    [Fact]
    public async Task Generation_deadlines_cancel_the_underlying_operation()
    {
        var slow = new SlowAi();
        Facade.Swap<IAi>(slow);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AiImage.Of("slow").Timeout(1).Generate());
        Assert.True(slow.Token.IsCancellationRequested);
    }

    sealed class SlowAi : IAi
    {
        public CancellationToken Token { get; private set; }
        public IChatClient Chat(AiOptions? options = null) => throw new NotSupportedException();
        public async Task<AiResult<T>> Generate<T>(AiRequest<T> request, AiOptions? options = null, CancellationToken cancellationToken = default)
        {
            Token = cancellationToken;
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("Expected cancellation.");
        }
    }
}
