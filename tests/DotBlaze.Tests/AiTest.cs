using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using DotBlaze.ArtificialIntelligence;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

[Collection("database")]
public class AiTest
{
    static Task<TestApp> App(Action<IServiceCollection>? configure = null) => TestApp.Create(configure: services =>
    {
        new AiServiceProvider().Register(services, new ConfigurationBuilder().Build());
        configure?.Invoke(services);
    });

    [Fact]
    public void Package_provider_and_migration_are_discovered()
    {
        var app = new AppAssembly(typeof(TestApp).Assembly);
        Assert.Contains(typeof(AiServiceProvider), app.Types(typeof(Provider)));
        Assert.Contains(typeof(CreateAiConversationsTable), app.Types(typeof(Migration)));
    }

    [Fact]
    public async Task Tools_run_and_the_complete_conversation_survives_a_new_agent()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var invocations = 0;
            var fake = Ai.Fake();
            fake.Respond(new ChatResponse(new ChatMessage(ChatRole.Assistant,
                [new FunctionCallContent("call-1", "weather", new Dictionary<string, object?> { ["city"] = "Jakarta" })])));
            fake.Respond(input =>
            {
                var result = Assert.Single(input.Messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>());
                Assert.Equal("call-1", result.CallId);
                Assert.Contains("sunny", JsonSerializer.Serialize(result.Result));
                return new(new ChatMessage(ChatRole.Assistant, "It is sunny."));
            });
            var agent = Ai.Agent("Be helpful.").ForUser("tenant:1:user:7").UsingTools(
                AIFunctionFactory.Create((string city) => { invocations++; return city + ": sunny"; }, "weather"));
            var response = await agent.Prompt("What is the weather?");
            Assert.Equal("It is sunny.", response.Text);
            Assert.Equal(1, invocations);
            Assert.NotNull(response.ConversationId);

            fake.Respond("Still sunny.");
            await Ai.Agent("Be helpful.").Continue(response.ConversationId!, "tenant:1:user:7").Prompt("And tomorrow?");
            var input = (AiChatInput)fake.Calls.Last().Input;
            Assert.Equal(6, input.Messages.Count); // system, user, call, result, answer, new user
            Assert.Single(input.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>());
            Assert.Single(input.Messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>());
            Assert.Equal("And tomorrow?", input.Messages.Last().Text);
        });
    }

    [Fact]
    public async Task Conversations_enforce_ownership_agent_identity_and_optimistic_concurrency()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var fake = Ai.Fake("hello");
            var response = await Ai.Agent().ForUser("tenant:1:user:1").Prompt("hi");
            var store = Facade.Resolve<IConversationStore>();
            var agent = typeof(Agent).FullName!;
            await Assert.ThrowsAsync<KeyNotFoundException>(() => store.Load(response.ConversationId!, "tenant:2:user:1", agent));
            await Assert.ThrowsAsync<KeyNotFoundException>(() => store.Load(response.ConversationId!, "tenant:1:user:1", "another-agent"));
            var snapshot = await store.Load(response.ConversationId!, "tenant:1:user:1", agent);
            await store.Save(snapshot, snapshot.Owner, snapshot.Agent, [new(ChatRole.User, "next"), new(ChatRole.Assistant, "yes")]);
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.Save(snapshot, snapshot.Owner, snapshot.Agent, [new(ChatRole.User, "stale")]));
            Assert.Equal(4, (await store.Load(snapshot.Id, snapshot.Owner, snapshot.Agent)).Messages.Count);
            await Assert.ThrowsAsync<KeyNotFoundException>(() => Ai.Agent().Continue(snapshot.Id, "intruder").Prompt("private?"));
            Assert.Single(fake.Calls);
        });
    }

    public sealed record Score([property: Range(1, 10)] int Value);

    [Fact]
    public async Task Structured_output_and_classification_are_checked_before_persistence()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var fake = Ai.Fake("""{"value":8}""", """{"value":99}""", """{"label":"positive"}""", """{"label":"outside"}""");
            var agent = Ai.Agent().ForUser("user:1");
            Assert.Equal(8, (await agent.Structured<Score>("score")).Value.Value);
            Assert.IsType<ChatResponseFormatJson>(((AiChatInput)fake.Calls[0].Input).Options!.ResponseFormat);
            await Assert.ThrowsAsync<ValidationException>(() => agent.Structured<Score>("invalid score"));
            Assert.Equal("positive", await agent.Classify("great", ["positive", "negative"]));
            await Assert.ThrowsAsync<JsonException>(() => agent.Classify("bad output", ["positive", "negative"]));
            var stored = await Facade.Resolve<IConversationStore>().Load(agent.ConversationId!, "user:1", typeof(Agent).FullName!);
            Assert.Equal(4, stored.Messages.Count);
            Assert.DoesNotContain(stored.Messages, m => m.Text.Contains("invalid score"));
        });
    }

    [Fact]
    public async Task Streams_save_only_when_consumed_and_forward_cancellation()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var fake = Ai.Fake();
            fake.RespondStream(new(ChatRole.Assistant, "Hello "), new(ChatRole.Assistant, "world"));
            var agent = Ai.Agent().ForUser("user:1");
            var text = "";
            await foreach (var chunk in agent.Stream("hi")) text += chunk.Text;
            Assert.Equal("Hello world", text);
            Assert.NotNull(agent.ConversationId);
            fake.RespondStream(new(ChatRole.Assistant, "partial"), new(ChatRole.Assistant, "unused"));
            await foreach (var _ in agent.Stream("interrupted")) break;
            var stored = await Facade.Resolve<IConversationStore>().Load(agent.ConversationId!, "user:1", typeof(Agent).FullName!);
            Assert.Equal(2, stored.Messages.Count);
            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => agent.Prompt("cancel", cancellationToken: canceled.Token));
            Assert.Equal(2, fake.Calls.Count);
        });
    }

    [Fact]
    public async Task Fakes_are_strict_support_media_and_do_not_leak_between_async_flows()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var fake = Ai.Fake("parent");
            fake.AssertNothingCalled();
            fake.Respond<IReadOnlyList<float[]>>([new float[] { .1f, .2f }]);
            var embeddings = await Ai.Generate(new GenerateEmbeddings(["text"], 2));
            Assert.Equal(.2f, embeddings.Value[0][1]);
            fake.AssertCalled("embeddings", call => ((GenerateEmbeddings)call.Input).Inputs[0] == "text");
            fake.AssertNotCalled("images");
            await Task.Run(async () =>
            {
                Ai.Fake("child");
                Assert.Equal("child", (await Ai.Agent().Prompt("hi")).Text);
            });
            Assert.Equal("parent", (await Ai.Agent().Prompt("hi")).Text);
            await Assert.ThrowsAsync<InvalidOperationException>(() => Ai.Agent().Prompt("unscripted"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Ai.Generate(new GenerateImages("unscripted")));
        });
    }

    public sealed class Coach(IAi ai, IConversationStore conversations) : Agent(ai, conversations)
    {
        public override string Instructions { get; init; } = "You are a coach.";
    }

    [Fact]
    public async Task Queued_agents_round_trip_the_queue_payload_and_use_the_fake()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var fake = Ai.Fake("ready", "queued");
            Assert.Equal("ready", (await Ai.Agent<Coach>().Prompt("direct")).Text);
            var events = Event.Fake();
            await new QueuedAgent<Coach> { Prompt = "work", Owner = "user:1", Options = new("local", "test") }.Dispatch().OnConnection("sync");
            fake.AssertCalled("text", call => ((AiChatInput)call.Input).Messages.Last().Text == "work" && call.Options?.Provider == "local");
            events.AssertDispatched<AgentCompleted>(e => e.Response.Text == "queued" && e.Response.ConversationId is not null);
            var queue = Queue.Fake();
            await new QueuedAgent<Coach> { Prompt = "stream", BroadcastChannel = new PrivateChannel("users.1").FullName }.Dispatch().OnQueue("ai");
            queue.AssertPushedOn<QueuedAgent<Coach>>("ai", job => job.BroadcastChannel == "private-users.1");
            var broadcast = new AgentStreamBroadcast("private-users.1", "ai.update", new { text = "chunk" });
            Assert.Equal("private-users.1", Assert.Single(broadcast.BroadcastOn()).FullName);
            Assert.Equal("ai.update", broadcast.BroadcastAs());
        });
    }

    [Fact]
    public async Task Queued_streams_broadcast_updates_completion_and_terminal_failure()
    {
        var hub = new RecordingHub();
        var app = await App(services => services.AddSingleton<IHubContext<BroadcastHub>>(hub));
        await app.Run(async () =>
        {
            Ai.Fake().RespondStream(new(ChatRole.Assistant, "one"), new(ChatRole.Assistant, "two"));
            await new QueuedAgent<Coach> { Prompt = "stream", Owner = "user:1", BroadcastChannel = "private-users.1" }
                .Dispatch().OnConnection("sync");
            Assert.Equal(["ai.update", "ai.update", "ai.completed"], hub.Events.Select(e => e.GetProperty("event").GetString()));
            Assert.All(hub.Events, e => Assert.Equal("private-users.1", e.GetProperty("channel").GetString()));
            Assert.False(string.IsNullOrEmpty(hub.Events.Last().GetProperty("data").GetProperty("conversationId").GetString()));
            Ai.Fake(); // An unscripted request fails inside the worker.
            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await new QueuedAgent<Coach> { Prompt = "fail", BroadcastChannel = "private-users.1" }.Dispatch().OnConnection("sync"));
            Assert.Equal("ai.failed", hub.Events.Last().GetProperty("event").GetString());
        });
    }

    sealed class RecordingHub : IHubContext<BroadcastHub>, IHubClients, IClientProxy
    {
        public List<JsonElement> Events { get; } = [];
        IHubClients IHubContext<BroadcastHub>.Clients => this;
        IGroupManager IHubContext<BroadcastHub>.Groups => throw new NotSupportedException();
        public IClientProxy All => this;
        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => this;
        public IClientProxy Client(string connectionId) => this;
        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => this;
        public IClientProxy Group(string groupName) => this;
        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => this;
        public IClientProxy Groups(IReadOnlyList<string> groupNames) => this;
        public IClientProxy User(string userId) => this;
        public IClientProxy Users(IReadOnlyList<string> userIds) => this;
        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            Assert.Equal("broadcast", method);
            Events.Add(JsonSerializer.SerializeToElement(args[0]));
            return Task.CompletedTask;
        }
    }
}
