using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

public class TalkingCommand : Command
{
    public override string Signature => "test:talk {text?} {--fail}";
    public override Task<int> Handle()
    {
        if (Argument("text") is { } text) Line(text);
        return Task.FromResult(Flag("fail") ? 3 : 0);
    }
}

[Collection("database")]
public class ScheduleFeaturesTest
{
    static readonly DateTimeOffset Noon = new(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);
    static ScheduleRunner Runner(TestApp app) => app.Services.GetRequiredService<ScheduleRunner>();

    static async Task<TestApp> App()
    {
        var app = await TestApp.Create(new() { ["cache:default"] = "database", ["mail:default"] = "array", ["mail:from:address"] = "app@example.com" });
        await app.Run(() => Cache.Flush());
        return app;
    }

    static async Task<int> Call(TestApp app, params string[] args) => await Commands.Call(app.Services, args, TextWriter.Null, TextWriter.Null, default);

    // The clock only moves while the scheduler waits.
    static FrozenClock Clock(ScheduleRunner runner, DateTimeOffset start, Func<DateTimeOffset, Task>? waited = null)
    {
        var clock = Date.Freeze(start);
        runner.Delay = async (by, _) => { clock.Advance(by); if (waited is not null) await waited(clock.GetUtcNow()); };
        return clock;
    }

    [Fact]
    public async Task Sub_minute_tasks_repeat_until_the_minute_is_over()
    {
        var app = await App();
        var runner = Runner(app);
        var seconds = new List<string>();
        FrozenClock? clock = null;
        await app.Run(() =>
        {
            Schedule.Call(() => seconds.Add("20@" + Date.UtcNow.Second)).EveryTwentySeconds();
            Schedule.Call(() => { seconds.Add("15@" + Date.UtcNow.Second); if (Date.UtcNow.Second == 15) clock!.Advance(TimeSpan.FromSeconds(17)); }).EveryFifteenSeconds().Name("fifteen").OnOneServer();
            Schedule.Call(() => seconds.Add("minute")).EveryMinute();
            Schedule.Call(() => seconds.Add("never")).DailyAt("13:00").EveryTenSeconds();
            return Task.CompletedTask;
        });
        using (clock = Clock(runner, Noon))
        {
            // The run at :15 takes 17 seconds, so the ones due at :20 and :30 drop out.
            Assert.Equal(3, (await runner.RunDue(Noon)).Count);
            Assert.Equal(["20@0", "15@0", "minute", "15@15", "20@40", "15@45"], seconds);
            Assert.Equal(Noon.AddSeconds(45), clock.GetUtcNow());
        }
        seconds.Clear();
        using (Clock(runner, Noon))   // a second server: the task for one server does not run again at the same times
        {
            await runner.RunDue(Noon);
            Assert.Equal(["20@0", "minute", "20@20", "15@30", "20@40"], seconds);
        }
    }

    [Fact]
    public async Task Interrupt_and_pause()
    {
        var app = await App();
        var runner = Runner(app);
        var runs = new List<string>();
        await app.Run(() =>
        {
            Schedule.Call(() => runs.Add("a@" + Date.UtcNow.Second)).EveryTenSeconds();
            Schedule.Call(() => runs.Add("always@" + Date.UtcNow.Second)).EveryThirtySeconds().EvenWhenPaused();
            return Task.CompletedTask;
        });
        Assert.Equal(0, await Call(app, "schedule:interrupt"));   // an old signal does not count
        using (Clock(runner, Noon, async now => { if (now.Second == 20) await Call(app, "schedule:interrupt"); })) await runner.RunDue(Noon);
        Assert.Equal(["a@0", "always@0", "a@10"], runs);

        runs.Clear();
        Assert.Equal(0, await Call(app, "schedule:pause"));
        using (Clock(runner, Noon, async now => { if (now.Second == 50) await Call(app, "schedule:continue"); })) await runner.RunDue(Noon);
        Assert.Equal(["always@0", "always@30", "a@50"], runs);

        var memory = await TestApp.Create();
        Assert.Equal(1, await Call(memory, "schedule:pause"));
    }

    [Fact]
    public async Task Output_goes_to_files_and_mail()
    {
        var app = await App();
        var root = Path.Combine(Path.GetTempPath(), "dotblaze-" + Guid.NewGuid().ToString("N"));
        string log = Path.Combine(root, "sub", "log.txt"), last = Path.Combine(root, "last.txt");
        var output = new StringWriter();
        await app.Run(() =>
        {
            Schedule.Command("test:talk hello").EveryMinute().AppendOutputTo(log).SendOutputTo(last).EmailOutputTo("a@example.com").EmailOutputOnFailure("never@example.com");
            Schedule.Command("test:talk broken --fail").EveryMinute().Name("Nightly").EmailOutputOnFailure(new[] { "b@example.com", "c@example.com" });
            Schedule.Command("test:talk").EveryMinute().EmailOutputTo("empty@example.com", onlyIfNotEmpty: true);
            // A file that cannot be written does not make the task fail.
            Schedule.Command("test:talk x").EveryMinute().SendOutputTo(Path.Combine(last, "not-a-folder")).OnFailure(_ => { Probe.Record(root, "failed"); return Task.CompletedTask; });
            Assert.Throws<InvalidOperationException>(() => Schedule.Call(() => { }).SendOutputTo("x"));
            return Task.CompletedTask;
        });
        try
        {
            await app.Run(async () => { await Runner(app).RunNow(Schedule.Events[0], output); await Runner(app).RunNow(Schedule.Events[0]); });
            await app.Run(async () => { foreach (var e in Schedule.Events.Skip(1).Take(3)) await Runner(app).RunNow(e); });
            Assert.Equal(["hello", "hello"], await File.ReadAllLinesAsync(log));
            Assert.Equal(["hello"], await File.ReadAllLinesAsync(last));
            Assert.Contains("hello", output.ToString());
            Assert.Empty(Probe.Of(root));

            var mails = app.Services.GetRequiredService<ArrayTransport>().Messages;
            Assert.Equal(["a@example.com", "a@example.com", "b@example.com,c@example.com"], mails.Select(m => string.Join(",", m.To.Mailboxes.Select(b => b.Address))));
            Assert.Equal("Scheduled task failed: Nightly", mails[2].Subject);
            Assert.Contains("broken", mails[2].TextBody);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Pings_report_the_outcome_and_never_fail_the_task()
    {
        var app = await App();
        await app.Run(async () =>
        {
            Http.Fake(new() { ["*/before"] = Http.Response(null, 500) });
            ScheduledEvent Ping(ScheduledEvent e) => e.PingBefore("https://ping.test/before").ThenPing("https://ping.test/after").PingOnSuccess("https://ping.test/ok").PingOnFailure("https://ping.test/bad");
            await Runner(app).RunNow(Ping(Schedule.Command("test:talk")));
            await Runner(app).RunNow(Ping(Schedule.Command("test:talk --fail")));
            var urls = ((HttpFake)Facade.Resolve<IHttpClientFactory>()).Sent.Select(r => r.Url.Split('/')[^1]);
            Assert.Equal(["before", "ok", "after", "before", "bad", "after"], urls);
        });
    }

    [Fact]
    public async Task Groups_share_settings()
    {
        var app = await App();
        await app.Run(() =>
        {
            Schedule.Group(e => e.DailyAt("8:00").OnOneServer(), () =>
            {
                Schedule.Command("a");
                Schedule.Command("b").At("9:00");
                Schedule.Group(e => e.Mondays(), () => Schedule.Command("c"));
                Assert.Throws<FormatException>(() => Schedule.Group(e => e.Cron("x x x x x"), () => Schedule.Command("bad")));
            });
            Schedule.Command("d");
            Assert.Equal(["a 0 8 * * * True", "b 0 9 * * * True", "c 0 8 * * 1 True", "d * * * * * False"],
                Schedule.Events.Select(e => $"{e.Summary} {e.Expression} {e.OneServer}"));
            return Task.CompletedTask;
        });
    }
}
