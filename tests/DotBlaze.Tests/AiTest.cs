using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using DotBlaze.ArtificialIntelligence;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

[Collection("database")]
public partial class AiTest
{
    static Task<TestApp> App(Action<IServiceCollection>? configure = null, Dictionary<string, string?>? settings = null) => TestApp.Create(settings, configure: services =>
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
            var agent = Ai.Agent("Be helpful.").ForUser("7").UsingTools(
                AIFunctionFactory.Create((string city) => { invocations++; return city + ": sunny"; }, "weather"));
            var response = await agent.Prompt("What is the weather?");
            Assert.Equal("It is sunny.", response.Text);
            Assert.Equal(1, invocations);
            Assert.NotNull(response.ConversationId);

            fake.Respond("Still sunny.");
            await Ai.Agent("Be helpful.").Continue(response.ConversationId!, "7").Prompt("And tomorrow?");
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
            using var clock = Date.Freeze(DateTimeOffset.UtcNow);
            var fake = Ai.Fake("hello");
            var response = await Ai.Agent().ForUser("1").Prompt("hi");
            var store = Facade.Resolve<IConversationStore>();
            var agent = typeof(Agent).FullName!;
            await Assert.ThrowsAsync<KeyNotFoundException>(() => store.Load(response.ConversationId!, "2", agent));
            await Assert.ThrowsAsync<KeyNotFoundException>(() => store.Load(response.ConversationId!, "1", "another-agent"));
            var snapshot = await store.Load(response.ConversationId!, "1", agent);
            await store.Save(snapshot, snapshot.Owner, snapshot.Agent, [new(ChatRole.User, "next"), new(ChatRole.Assistant, "yes")]);
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.Save(snapshot, snapshot.Owner, snapshot.Agent, [new(ChatRole.User, "stale")]));
            Assert.Equal(4, (await store.Load(snapshot.Id, snapshot.Owner, snapshot.Agent)).Messages.Count);
            await Assert.ThrowsAsync<KeyNotFoundException>(() => Ai.Agent().Continue(snapshot.Id, "2").Prompt("private?"));
            Assert.Single(fake.Calls);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Conversation_schema_round_trips_messages_and_uses_configured_tables_for_rollback(bool custom)
    {
        var conversations = custom ? "chat_threads" : "agent_conversations";
        var messages = custom ? "chat_messages" : "agent_conversation_messages";
        var app = await App(settings: custom ? new()
        {
            ["ai:conversations:tables:conversations"] = conversations,
            ["ai:conversations:tables:messages"] = messages,
        } : null);
        await app.Run(async () =>
        {
            using var clock = Date.Freeze(DateTimeOffset.UtcNow);
            var store = Facade.Resolve<IConversationStore>();
            var prompt = new string('a', 300);
            var id = await store.Save(null, "12", "coach",
            [
                new(ChatRole.User, [new TextContent(prompt), new UriContent("https://example.test/photo.png", "image/png")]),
                new(ChatRole.Assistant, "First answer") { MessageId = "provider-message" },
            ]);
            var conversation = (await DB.Table(conversations).Find(id))!;
            Assert.Equal(12L, Convert.ToInt64(conversation["user_id"]));
            Assert.Equal(prompt[..255], conversation["title"]);
            Assert.DoesNotContain("participant_type", conversation.Keys);
            Assert.DoesNotContain("participant_id", conversation.Keys);
            Assert.DoesNotContain("owner", conversation.Keys);
            Assert.DoesNotContain("messages", conversation.Keys);
            var rows = await DB.Table(messages).Where("conversation_id", id).Get();
            Assert.Equal(2, rows.Count);
            Assert.All(rows, row =>
            {
                Assert.Equal(12L, Convert.ToInt64(row["user_id"]));
                Assert.Equal("coach", row["agent"]);
                Assert.Equal("completed", row["status"]);
                Assert.DoesNotContain("participant_type", row.Keys);
                Assert.DoesNotContain("participant_id", row.Keys);
                foreach (var column in new[] { "attachments", "steps", "usage", "meta" })
                    using (JsonDocument.Parse((string)row[column]!)) { }
            });
            var user = rows.Single(row => (string)row["role"]! == "user");
            Assert.Equal(prompt, user["content"]);
            using (var attachments = JsonDocument.Parse((string)user["attachments"]!))
                Assert.Equal(1, attachments.RootElement.GetArrayLength());
            var snapshot = await store.Load(id, "12", "coach");
            Assert.Equal("provider-message", snapshot.Messages[1].MessageId);
            Assert.IsType<UriContent>(snapshot.Messages[0].Contents[1]);
            await store.Save(snapshot, "12", "coach", [new(ChatRole.User, "Next question"), new(ChatRole.Assistant, "Next answer")]);
            Assert.Equal([prompt, "First answer", "Next question", "Next answer"],
                (await store.Load(id, "12", "coach")).Messages.Select(message => message.Text));
            Assert.Equal(4, await DB.Table(messages).Where("conversation_id", id).Count());

            var migrator = Facade.Resolve<Migrator>();
            await migrator.Rollback();
            await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(() => DB.Table(messages).Count());
            await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(() => DB.Table(conversations).Count());
            await migrator.Migrate();
            Assert.Equal(0, await DB.Table(conversations).Count());
            Assert.Equal(0, await DB.Table(messages).Count());
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Interrupted_message_inserts_roll_back_the_entire_turn(bool continuation)
    {
        var app = await App();
        await app.Run(async () =>
        {
            var store = Facade.Resolve<IConversationStore>();
            StoredConversation? snapshot = null;
            if (continuation)
            {
                var id = await store.Save(null, "1", "coach", [new(ChatRole.User, "hi"), new(ChatRole.Assistant, "hello")]);
                snapshot = await store.Load(id, "1", "coach");
            }
            using var canceled = new CancellationTokenSource();
            using (Instrumentation.Listen<QueryExecuted>(query =>
            {
                if (query.Sql.StartsWith("INSERT", StringComparison.OrdinalIgnoreCase) && query.Sql.Contains("agent_conversation_messages"))
                    canceled.Cancel();
            }))
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.Save(snapshot, "1", "coach",
                    [new(ChatRole.User, "interrupted"), new(ChatRole.Assistant, "not saved")], canceled.Token));
            Assert.Equal(continuation ? 1 : 0, await DB.Table("agent_conversations").Count());
            Assert.Equal(continuation ? 2 : 0, await DB.Table("agent_conversation_messages").Count());
            if (snapshot is not null)
            {
                Assert.Equal(snapshot.Version, (await store.Load(snapshot.Id, "1", "coach")).Version);
                await store.Save(snapshot, "1", "coach", [new(ChatRole.User, "retry"), new(ChatRole.Assistant, "saved")]);
            }
        });
    }

    [Theory]
    [InlineData("user:1")]
    [InlineData("-1")]
    [InlineData("9223372036854775808")]
    public async Task Database_conversations_reject_non_numeric_or_out_of_range_user_ids(string owner)
    {
        var app = await App();
        await app.Run(async () =>
        {
            var store = Facade.Resolve<IConversationStore>();
            await Assert.ThrowsAsync<ArgumentException>(() => store.Save(null, owner, "coach", [new(ChatRole.User, "hi")]));
            await Assert.ThrowsAsync<ArgumentException>(() => store.Load("missing", owner, "coach"));
            Assert.Equal(0, await DB.Table("agent_conversations").Count());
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
            var agent = Ai.Agent().ForUser("1");
            Assert.Equal(8, (await agent.Structured<Score>("score")).Value.Value);
            Assert.IsType<ChatResponseFormatJson>(((AiChatInput)fake.Calls[0].Input).Options!.ResponseFormat);
            await Assert.ThrowsAsync<ValidationException>(() => agent.Structured<Score>("invalid score"));
            Assert.Equal("positive", await agent.Classify("great", ["positive", "negative"]));
            await Assert.ThrowsAsync<JsonException>(() => agent.Classify("bad output", ["positive", "negative"]));
            var stored = await Facade.Resolve<IConversationStore>().Load(agent.ConversationId!, "1", typeof(Agent).FullName!);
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
            var agent = Ai.Agent().ForUser("1");
            var text = "";
            await foreach (var chunk in agent.Stream("hi")) text += chunk.Text;
            Assert.Equal("Hello world", text);
            Assert.NotNull(agent.ConversationId);
            fake.RespondStream(new(ChatRole.Assistant, "partial"), new(ChatRole.Assistant, "unused"));
            await foreach (var _ in agent.Stream("interrupted")) break;
            var stored = await Facade.Resolve<IConversationStore>().Load(agent.ConversationId!, "1", typeof(Agent).FullName!);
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
            await new QueuedAgent<Coach> { Prompt = "work", Owner = "1", Options = new("local", "test") }.Dispatch().OnConnection("sync");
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
            await new QueuedAgent<Coach> { Prompt = "stream", Owner = "1", BroadcastChannel = "private-users.1" }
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
