using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DotBlaze.ArtificialIntelligence;
using Microsoft.Extensions.AI;

namespace DotBlaze.Tests;

public partial class AiTest
{
    public sealed record NestedScore([property: Range(1, 5)] int Value);
    public sealed record NestedReview(List<NestedScore> Scores, Dictionary<string, NestedScore> ByName);
    public sealed class TypedReviewHandler : IAgentResponseHandler<NestedReview>
    {
        public static NestedReview? Last;
        public Task Handle(StructuredAgentResponse<NestedReview> response) { Last = response.Value; return Task.CompletedTask; }
    }
    public sealed class TypedLabelHandler : IAgentResponseHandler<string>
    {
        public static string? Last;
        public Task Handle(StructuredAgentResponse<string> response) { Last = response.Value; return Task.CompletedTask; }
    }

    [Theory]
    [InlineData("{\"scores\":[{\"value\":9}],\"byName\":{}}")]
    [InlineData("{\"scores\":[],\"byName\":{\"bad\":{\"value\":9}}}")]
    public async Task Nested_validation_rejects_invalid_values_without_saving(string json)
    {
        var app = await App();
        await app.Run(async () =>
        {
            Ai.Fake(json);
            var agent = Ai.Agent().ForUser("1");
            await Assert.ThrowsAsync<ValidationException>(() => agent.Structured<NestedReview>("review"));
            Assert.Null(agent.ConversationId);
            Assert.Equal(0, await DB.Table("agent_conversations").Count());
        });
    }

    [Fact]
    public async Task Queued_typed_results_validate_and_invoke_typed_handlers()
    {
        var app = await App();
        await app.Run(async () =>
        {
            TypedReviewHandler.Last = null;
            TypedLabelHandler.Last = null;
            var fake = Ai.Fake("{\"scores\":[{\"value\":3}],\"byName\":{}}", "{\"label\":\"positive\"}");
            await Ai.Agent().QueueStructured<NestedReview>("review", chatOptions: new() { Temperature = .25f, MaxOutputTokens = 123 })
                .Then<NestedReview, TypedReviewHandler>().OnConnection("sync");
            Assert.Equal(3, Assert.Single(TypedReviewHandler.Last!.Scores).Value);
            var first = (AiChatInput)fake.Calls[0].Input;
            Assert.Equal(.25f, first.Options!.Temperature);
            Assert.Equal(123, first.Options.MaxOutputTokens);
            Assert.IsType<ChatResponseFormatJson>(first.Options.ResponseFormat);
            await Ai.Agent().QueueClassify("nice", ["positive", "negative"])
                .Then<string, TypedLabelHandler>().OnConnection("sync");
            Assert.Equal("positive", TypedLabelHandler.Last);
        });
    }

    [Fact]
    public async Task Queued_options_are_snapshotted_and_survive_serialization()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var fake = Ai.Fake("done");
            var queue = Queue.Fake();
            var options = new ChatOptions { Temperature = .3f, MaxOutputTokens = 80,
                Reasoning = new() { Effort = ReasoningEffort.Low },
                AdditionalProperties = new() { [AiChatOptions.CachePrompt] = true } };
            await Ai.Agent().WithContextTokenBudget(2000).Queue("work", chatOptions: options);
            QueuedAgent? job = null;
            queue.AssertPushed<QueuedAgent>(j => { job = j; return true; });
            options.Temperature = .9f;
            var serializer = new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
                    .WithAddedModifier(info =>
                    {
                        if (!typeof(Job).IsAssignableFrom(info.Type)) return;
                        for (var i = info.Properties.Count - 1; i >= 0; i--)
                            if (info.Properties[i].Set is null || info.Properties[i].Name == "attempts") info.Properties.RemoveAt(i);
                    }),
            };
            var restored = JsonSerializer.Deserialize<QueuedAgent>(JsonSerializer.Serialize(job, serializer), serializer)!;
            await restored.Handle();
            var input = (AiChatInput)Assert.Single(fake.Calls).Input;
            Assert.Equal(.3f, input.Options!.Temperature);
            Assert.Equal(80, input.Options.MaxOutputTokens);
            Assert.Equal(ReasoningEffort.Low, input.Options.Reasoning!.Effort);
            Assert.Equal(true, input.Options.AdditionalProperties![AiChatOptions.CachePrompt]);
        });
    }

    [Theory]
    [InlineData("background")]
    [InlineData("history")]
    [InlineData("token")]
    public async Task Agent_and_queue_reject_remote_state_before_any_request(string mode)
    {
        var fake = new AiFake().Respond("unused");
        var options = new ChatOptions();
        if (mode == "background") options.AllowBackgroundResponses = true;
        if (mode == "history") options.ConversationId = "resp_previous";
        if (mode == "token") options.ContinuationToken = ResponseContinuationToken.FromBytes(new byte[] { 1 });
        var agent = new Agent(fake);
        await Assert.ThrowsAsync<NotSupportedException>(() => agent.Prompt("x", chatOptions: options));
        Assert.Throws<NotSupportedException>(() => agent.Stream("x", chatOptions: options));
        Assert.Throws<NotSupportedException>(() => agent.Queue("x", chatOptions: options));
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public void Queue_rejects_executable_options_and_invalid_labels()
    {
        var agent = new Agent(new AiFake());
        Assert.Throws<NotSupportedException>(() => agent.Queue("x", chatOptions: new() { Tools = [AIFunctionFactory.Create(() => 1)] }));
        Assert.Throws<NotSupportedException>(() => agent.Queue("x", chatOptions: new() { AdditionalProperties = new() { ["callback"] = (Action)(() => { }) } }));
        Assert.Throws<ArgumentException>(() => agent.QueueClassify("x", ["duplicate", "duplicate"]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Token_budget_retains_instructions_and_whole_tool_turns_without_erasing_history(bool stream)
    {
        var app = await App();
        await app.Run(async () =>
        {
            var store = Facade.Resolve<IConversationStore>();
            List<ChatMessage> history = [new(ChatRole.User, new string('x', 5000)), new(ChatRole.Assistant, "old answer"),
                new(ChatRole.User, "recent"), new(ChatRole.Assistant, [new FunctionCallContent("call", "sum")]),
                new(ChatRole.Tool, [new FunctionResultContent("call", 42)]), new(ChatRole.Assistant, "42")];
            var id = await store.Save(null, "1", typeof(Agent).FullName!, history);
            var fake = Ai.Fake("next");
            var agent = Ai.Agent("keep instructions").Continue(id, "1").WithContextTokenBudget(600);
            if (stream) await agent.Stream("continue").Collect(); else await agent.Prompt("continue");
            var input = (AiChatInput)Assert.Single(fake.Calls).Input;
            Assert.Equal("keep instructions", input.Messages[0].Text);
            Assert.DoesNotContain(input.Messages, m => m.Text == history[0].Text);
            Assert.Single(input.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>());
            Assert.Single(input.Messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>());
            Assert.True(AgentContextBudget.Estimate(input.Messages) <= 600);
            var saved = await store.Load(id, "1", typeof(Agent).FullName!);
            Assert.Equal(8, saved.Messages.Count);
            Assert.Equal(history[0].Text, saved.Messages[0].Text);
        });
    }

    [Fact]
    public async Task Summary_is_bounded_tool_free_and_never_persisted()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var store = Facade.Resolve<IConversationStore>();
            List<ChatMessage> history = [];
            for (var i = 0; i < 8; i++) { history.Add(new(ChatRole.User, "turn " + i + new string('x', 150))); history.Add(new(ChatRole.Assistant, "answer " + i)); }
            var id = await store.Save(null, "1", typeof(Agent).FullName!, history);
            var fake = Ai.Fake("brief earlier facts", "final answer");
            await Ai.Agent().Continue(id, "1").WithContextTokenBudget(650, summarize: true, maxSummaryTokens: 50).Prompt("continue");
            Assert.Equal(2, fake.Calls.Count);
            var summary = (AiChatInput)fake.Calls[0].Input;
            Assert.True(summary.Options!.Tools is null or { Count: 0 });
            Assert.Equal(50, summary.Options.MaxOutputTokens);
            var final = (AiChatInput)fake.Calls[1].Input;
            Assert.Contains(final.Messages, m => m.Role == ChatRole.Assistant && m.Text.Contains("brief earlier facts"));
            var saved = await store.Load(id, "1", typeof(Agent).FullName!);
            Assert.Equal(history.Count + 2, saved.Messages.Count);
            Assert.DoesNotContain(saved.Messages, m => m.Text.Contains("brief earlier facts"));
        });
    }

    [Fact]
    public async Task Impossible_budget_and_cancellation_do_not_call_model()
    {
        var fake = new AiFake().Respond("unused");
        await Assert.ThrowsAsync<InvalidOperationException>(() => new Agent(fake).WithContextTokenBudget(1).Prompt("too long"));
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new Agent(fake).WithContextTokenBudget(100, true).Prompt("x", cancellationToken: cancel.Token));
        Assert.Empty(fake.Calls);
    }
}
