using System.Runtime.CompilerServices;
using System.Text.Json;
using DotBlaze.ArtificialIntelligence;
using Microsoft.Extensions.AI;

namespace DotBlaze.Tests;

public partial class AiTest
{
    [Fact]
    public async Task Attachments_survive_prompt_stream_structured_output_and_queue_continuation()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var fake = Ai.Fake("image read", "document read", """{"value":5}""", "queued");
            var image = new DataContent(new byte[] { 1, 2, 3 }, "image/png") { Name = "photo.png" };
            var first = await Ai.Agent().ForUser("4").Prompt("Look", attachments: [image]);
            var agent = Ai.Agent().Continue(first.ConversationId!, "4");
            await foreach (var _ in agent.Stream("Read", attachments: [new HostedFileContent("file-1") { MediaType = "application/pdf" }])) { }
            await agent.Structured<Score>("Score", attachments: [new UriContent("https://example.test/photo.png", "image/png")]);
            await agent.Queue("Again", attachments: [image]).OnConnection("sync");
            var stored = await Facade.Resolve<IConversationStore>().Load(first.ConversationId!, "4", typeof(Agent).FullName!);
            Assert.Equal(8, stored.Messages.Count);
            Assert.Equal(image.Data.ToArray(), Assert.IsType<DataContent>(stored.Messages[0].Contents[1]).Data.ToArray());
            Assert.IsType<HostedFileContent>(stored.Messages[2].Contents[1]);
            Assert.IsType<UriContent>(stored.Messages[4].Contents[1]);
            Assert.IsType<DataContent>(stored.Messages[6].Contents[1]);
            Assert.All(fake.Prompts, prompt => Assert.Single(prompt.Attachments));
            await Assert.ThrowsAsync<ArgumentException>(() => agent.Prompt("bad", attachments: [new FunctionCallContent("id", "do_not_run")]));
            Assert.Equal(4, fake.Calls.Count);
        });
    }

    [Fact]
    public async Task Context_limits_keep_whole_tool_turns_and_never_remove_stored_messages()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var store = Facade.Resolve<IConversationStore>();
            var id = await store.Save(null, "1", typeof(Agent).FullName!,
            [
                new(ChatRole.User, "old"), new(ChatRole.Assistant, "old answer"),
                new(ChatRole.User, "recent"),
                new(ChatRole.Assistant, [new FunctionCallContent("sum-1", "sum")]),
                new(ChatRole.Tool, [new FunctionResultContent("sum-1", 42)]),
                new(ChatRole.Assistant, "42"),
            ]);
            var fake = Ai.Fake("next", "queued");
            var agent = Ai.Agent("instructions").Continue(id, "1").WithContextLimit(1);
            await agent.Prompt("follow-up");
            var input = (AiChatInput)fake.Calls[0].Input;
            Assert.DoesNotContain(input.Messages, m => m.Text.StartsWith("old"));
            Assert.Equal("instructions", input.Messages[0].Text);
            Assert.Single(input.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>());
            Assert.Single(input.Messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>());
            Assert.Equal(8, (await store.Load(id, "1", typeof(Agent).FullName!)).Messages.Count);
            await agent.Queue("queued follow-up").OnConnection("sync");
            Assert.DoesNotContain(((AiChatInput)fake.Calls[1].Input).Messages, m => m.Text == "recent");
            var saved = await store.Load(id, "1", typeof(Agent).FullName!);
            Assert.Equal(10, saved.Messages.Count);
            Assert.Equal(["old", "old answer", "recent", "", "", "42", "follow-up", "next", "queued follow-up", "queued"], saved.Messages.Select(m => m.Text));
            Assert.Equal(["queued", "queued follow-up"], (await store.PaginateMessages(id, "1", typeof(Agent).FullName!, perPage: 2)).Items.Select(m => m.Message.Text));
        });
    }

    [Fact]
    public async Task Conversation_pages_and_deletion_enforce_owner_and_agent_and_order_equal_timestamps()
    {
        var app = await App();
        await app.Run(async () =>
        {
            using var clock = Date.Freeze(DateTimeOffset.UtcNow);
            var store = Facade.Resolve<IConversationStore>();
            var id = await store.Save(null, "1", "coach",
                [new(ChatRole.User, "first"), new(ChatRole.Assistant, "second"), new(ChatRole.User, "third"), new(ChatRole.Assistant, "fourth")]);
            await store.Save(null, "2", "coach", [new(ChatRole.User, "private")]);
            await store.Save(null, "1", "other", [new(ChatRole.User, "other")]);
            var page = await store.Paginate("1", "coach", perPage: 1);
            Assert.Equal(1, page.Total);
            Assert.Equal(id, Assert.Single(page.Items).Id);
            var messages = await store.PaginateMessages(id, "1", "coach", perPage: 2);
            Assert.Equal(["fourth", "third"], messages.Items.Select(m => m.Message.Text));
            Assert.Equal(["second", "first"], (await store.PaginateMessages(id, "1", "coach", 2, 2)).Items.Select(m => m.Message.Text));
            await Assert.ThrowsAsync<KeyNotFoundException>(() => store.PaginateMessages(id, "2", "coach"));
            await Assert.ThrowsAsync<KeyNotFoundException>(() => store.Delete(id, "1", "other"));
            await Assert.ThrowsAsync<KeyNotFoundException>(() => store.Delete(id, "2", "coach"));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.Paginate("1", "coach", 0));
            using var cancellation = new CancellationTokenSource();
            using (Instrumentation.Listen<QueryExecuted>(query =>
            {
                if (query.Sql.StartsWith("DELETE", StringComparison.OrdinalIgnoreCase)) cancellation.Cancel();
            }))
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.Delete(id, "1", "coach", cancellation.Token));
            Assert.Equal(4, (await store.Load(id, "1", "coach")).Messages.Count);
            await store.Delete(id, "1", "coach");
            Assert.Equal(0, await DB.Table("agent_conversation_messages").Where("conversation_id", id).Count());
            Assert.Equal(2, await DB.Table("agent_conversations").Count());
            await Assert.ThrowsAsync<KeyNotFoundException>(() => store.Load(id, "1", "coach"));
        });
    }

    sealed class MiddlewareAgent(AiFake ai, List<string> calls) : Agent(ai)
    {
        public override IEnumerable<Func<IChatClient, IChatClient>> Middleware() =>
            [inner => new RecordingMiddleware(inner, "outer", calls), inner => new RecordingMiddleware(inner, "inner", calls)];
    }

    sealed class RecordingMiddleware(IChatClient inner, string name, List<string> calls) : DelegatingChatClient(inner)
    {
        public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            calls.Add(name + ":before");
            try { return await base.GetResponseAsync(messages, options, cancellationToken); }
            finally { calls.Add(name + ":after"); }
        }
        public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            calls.Add(name + ":before");
            try { await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken)) yield return update; }
            finally { calls.Add(name + ":after"); }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Agent_middleware_surrounds_the_whole_tool_loop_in_declaration_order(bool streaming)
    {
        var fake = new AiFake().Respond(new ChatResponse(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("id", "sum")])))
            .Respond("42");
        var calls = new List<string>();
        var agent = new MiddlewareAgent(fake, calls).UsingTools(AIFunctionFactory.Create(() => 42, "sum"));
        if (streaming) await foreach (var _ in agent.Stream("sum")) { }
        else await agent.Prompt("sum");
        Assert.Equal(["outer:before", "inner:before", "inner:after", "outer:after"], calls);
        Assert.Equal(2, fake.Calls.Count);
    }
}
