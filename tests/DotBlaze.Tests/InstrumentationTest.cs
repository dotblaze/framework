using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

public sealed class Ping : Job, IShouldQueue
{
    public override Task Handle() => Task.CompletedTask;
}

public sealed record SomethingHappened(string What);

[Collection("database")]
public class InstrumentationTest
{
    [Fact]
    public async Task Framework_events_reach_listeners_of_their_app()
    {
        var app = await TestApp.Create();
        var seen = new List<string>();
        void Add(string what) { lock (seen) seen.Add(what); }

        await app.Run(async () =>
        {
            using var queries = Instrumentation.Listen<QueryExecuted>(q => { if (q.Sql.Contains("authors")) Add("query"); });
            Instrumentation.Listen<JobQueued>(j => Add($"queued:{j.Name}:{j.Queue}"));
            Instrumentation.Listen<JobProcessing>(j => Add($"processing:{j.Name}:{j.Attempt}"));
            Instrumentation.Listen<JobProcessed>(j => Add($"processed:{j.Name}"));
            Instrumentation.Listen<CacheMissed>(c => Add($"miss:{c.Key}"));
            Instrumentation.Listen<CacheKeyWritten>(c => Add($"write:{c.Key}"));
            Instrumentation.Listen<CacheHit>(c => Add($"hit:{c.Key}"));
            Instrumentation.Listen<EventDispatched>(e => Add($"event:{e.Event.GetType().Name}"));
            Instrumentation.Listen<ExceptionReported>(e => Add($"exception:{e.Exception.Message}"));
            Instrumentation.Listen<CommandFinished>(c => Add($"command:{c.Name}:{c.ExitCode}"));
            Instrumentation.Listen<GateEvaluated>(g => Add($"gate:{g.Ability}:{g.Allowed}"));
            Instrumentation.Listen<MailSent>(m => Add($"mail:{m.Message.Subject}"));
            Instrumentation.Listen<HttpClientRequestSent>(h => Add($"http:{(int)h.Response!.StatusCode}:{h.RequestBody}"));
            Instrumentation.Listen<JobProcessed>(_ => throw new InvalidOperationException("a broken listener is ignored"));

            await Author.Create(new { Name = "Ada" });
            await new Ping().Dispatch();
            await ServiceScope.Current.GetRequiredService<Worker>().RunNext("default");
            await Cache.Remember("answer", TimeSpan.FromMinutes(1), () => Task.FromResult(42));
            await Cache.Get<int>("answer");
            await Event.Dispatch(new SomethingHappened("now"));
            await Exceptions.Report(new InvalidOperationException("reported"));
            Gate.Define<Member>("publish", (Member _) => true);
            await Gate.Allows("publish");
            await Mail.To("ada@example.test").Send(new HelloMail());
            Http.Fake(new() { ["example.test/*"] = new FakeResponse(new { ok = true }, 201, null) });
            await Http.Post("https://example.test/hooks", new { id = 1 });
            using (Instrumentation.Pause()) await Cache.Get<int>("paused");
        });
        await Commands.Call(app.Services, ["queue:failed"], TextWriter.Null, TextWriter.Null, default);

        Assert.Contains("query", seen);
        Assert.Contains("queued:Ping:default", seen);
        Assert.Contains("processing:Ping:1", seen);
        Assert.Contains("processed:Ping", seen);
        Assert.Equal(["miss:answer", "write:answer", "hit:answer"], seen.Where(s => s.EndsWith(":answer")));
        Assert.Contains("event:SomethingHappened", seen);
        Assert.Contains("exception:reported", seen);
        Assert.Contains("gate:publish:False", seen);   // guests are denied
        Assert.Contains("mail:Hello", seen);
        Assert.Contains("http:201:{\"id\":1}", seen);
        Assert.DoesNotContain("miss:paused", seen);
        Assert.Contains("command:queue:failed:0", seen);

        // Another app does not see these listeners.
        var other = await TestApp.Create();
        var before = seen.Count;
        await other.Run(() => Author.Create(new { Name = "Grace" }));
        Assert.Equal(before, seen.Count);
    }
}

public sealed class HelloMail : Mailable
{
    public override MailMessage Build() => new MailMessage().Subject("Hello").Line("Hi");
}
