using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

public class RecordCommand : Command
{
    public override string Signature => "test:record {key} {--value=ran}";
    public override Task<int> Handle()
    {
        Probe.Record(Argument("key")!, Option("value")!);
        return Task.FromResult(Argument("key")!.EndsWith("fail") ? 1 : 0);
    }
}

[Collection("database")]
public class ScheduleTest
{
    static DateTimeOffset At(string time) => DateTimeOffset.Parse(time + "Z", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void Cron_expressions_match_like_cron()
    {
        var mondayNine = new DateTime(2026, 11, 23, 9, 0, 0);    // a Monday
        Assert.True(CronExpression.Parse("* * * * *").Matches(mondayNine));
        Assert.True(CronExpression.Parse("0 9 * * 1-5").Matches(mondayNine));
        Assert.False(CronExpression.Parse("0 9 * * 0,6").Matches(mondayNine));
        Assert.True(CronExpression.Parse("*/15 9-17 * * *").Matches(mondayNine.AddMinutes(45)));
        Assert.False(CronExpression.Parse("*/15 9-17 * * *").Matches(mondayNine.AddMinutes(50)));
        Assert.True(CronExpression.Parse("0 9 23 * 0").Matches(mondayNine));      // day-of-month or day-of-week
        Assert.True(CronExpression.Parse("0 0 L * *").Matches(new DateTime(2026, 2, 28)));
        Assert.False(CronExpression.Parse("0 0 L * *").Matches(new DateTime(2026, 2, 27)));
        Assert.True(CronExpression.Parse("0 0 * * 7").Matches(new DateTime(2026, 11, 22)));   // 7 = Sunday
        Assert.Throws<FormatException>(() => CronExpression.Parse("61 * * * *"));
        Assert.Throws<FormatException>(() => CronExpression.Parse("* * *"));
    }

    [Fact]
    public async Task Frequencies_build_cron_expressions()
    {
        var app = await TestApp.Create();
        await app.Run(() =>
        {
            Assert.Equal("*/5 * * * *", Schedule.Call(() => { }).EveryFiveMinutes().Expression);
            Assert.Equal("30 13 * * *", Schedule.Call(() => { }).DailyAt("13:30").Expression);
            Assert.Equal("0 1,13 * * *", Schedule.Call(() => { }).TwiceDaily().Expression);
            Assert.Equal("0 8 * * 1", Schedule.Call(() => { }).WeeklyOn(DayOfWeek.Monday, "8:00").Expression);
            Assert.Equal("0 9 * * 1-5", Schedule.Call(() => { }).Weekdays().At("9:00").Expression);
            Assert.Equal("0 0 1 1,4,7,10 *", Schedule.Call(() => { }).Quarterly().Expression);
            Assert.Equal("0 17 L * *", Schedule.Call(() => { }).LastDayOfMonth("17:00").Expression);
            Assert.Equal("5 */2 * * *", Schedule.Command("x").EveryTwoHours(5).Expression);
            Assert.Throws<ArgumentException>(() => Schedule.Call(() => { }).DailyAt("25:00"));
            Assert.Throws<FormatException>(() => Schedule.Call(() => { }).Cron("* * * * 9"));

            var next = Schedule.Call(() => { }).DailyAt("13:00").NextDue(At("2026-11-26T13:00:00"));
            Assert.Equal(At("2026-11-27T13:00:00"), next);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Runs_due_commands_jobs_and_closures_with_conditions()
    {
        var app = await TestApp.Create();
        var key = Guid.NewGuid().ToString("N");
        var runner = app.Services.GetRequiredService<ScheduleRunner>();
        await app.Run(async () =>
        {
            var author = await Author.Create(new { Name = "Ali", Password = "x" });
            Schedule.Command($"test:record {key} --value=\"from cron\"").Hourly();
            Schedule.Job(new RecordJob { Key = key, Author = author }).DailyAt("13:00");
            Schedule.Call(() => Probe.Record(key, "closure")).EveryMinute().When(() => true);
            Schedule.Call(() => Probe.Record(key, "skipped")).EveryMinute().Skip(() => true);
            Schedule.Call(() => Probe.Record(key, "production only")).EveryMinute().Environments("production");
            Schedule.Call(() => Probe.Record(key, "jakarta 7am")).DailyAt("07:00").Timezone("Asia/Jakarta");
            Schedule.Call(() => throw new InvalidOperationException("boom")).EveryMinute().Name("failing")
                .OnFailure(e => { Probe.Record(key, "failure hook: " + e.Message); return Task.CompletedTask; })
                .After(() => { Probe.Record(key, "after hook"); return Task.CompletedTask; });
        });

        var ran = await runner.RunDue(At("2026-11-26T12:00:30"));
        Assert.Equal(["from cron", "closure", "failure hook: boom", "after hook"], Probe.Of(key).Reverse());
        Assert.Equal(3, ran.Count);

        await runner.RunDue(At("2026-11-26T13:00:00"));
        Assert.Equal(1, await app.Run(() => DB.Table("jobs").Count()));   // the job was dispatched to the queue

        Probe.Runs.TryRemove(key, out _);
        await runner.RunDue(At("2026-11-27T00:00:00"));                  // 07:00 in Jakarta
        Assert.Contains("jakarta 7am", Probe.Of(key));
    }

    [Fact]
    public async Task Overlapping_and_one_server_runs_are_skipped()
    {
        var app = await TestApp.Create();
        var key = Guid.NewGuid().ToString("N");
        var runner = app.Services.GetRequiredService<ScheduleRunner>();
        var release = new TaskCompletionSource();
        await app.Run(() =>
        {
            Schedule.Call(async () => { Probe.Record(key, "long"); await release.Task; }).EveryMinute().Name("long").WithoutOverlapping().RunInBackground();
            Schedule.Call(() => Probe.Record(key, "once")).EveryMinute().Name("once").OnOneServer();
            return Task.CompletedTask;
        });

        var first = runner.RunDue(At("2026-11-26T10:00:00"));
        await Task.Delay(100);
        await runner.RunDue(At("2026-11-26T10:00:00"));   // a second server in the same minute
        await runner.RunDue(At("2026-11-26T10:01:00"));   // the long run is still going
        release.SetResult();
        await first;

        Assert.Equal(1, Probe.Of(key).Count(x => x == "long"));
        Assert.Equal(2, Probe.Of(key).Count(x => x == "once"));   // once per minute
    }

    [Fact]
    public async Task Commands_list_test_and_prune()
    {
        var app = await TestApp.Create();
        var key = Guid.NewGuid().ToString("N");
        await app.Run(() =>
        {
            Schedule.Command($"test:record {key}").Daily().Name("record");
            return Task.CompletedTask;
        });
        var output = new StringWriter();
        Assert.Equal(0, await Commands.Call(app.Services, ["schedule:list"], output, output, default));
        Assert.Contains("0 0 * * *", output.ToString());
        Assert.Contains("record", output.ToString());

        Assert.Equal(0, await Commands.Call(app.Services, ["schedule:test", "record"], output, output, default));
        Assert.Equal(["ran"], Probe.Of(key));

        await app.Run(() => DB.Table("job_batches").Insert(new
        {
            id = "old", name = "", total_jobs = 0, pending_jobs = 0, failed_jobs = 0, failed_job_ids = "[]", options = "{}",
            created_at = 0L, finished_at = 1L,
        }));
        Assert.Equal(0, await Commands.Call(app.Services, ["queue:prune-batches", "--hours=1"], output, output, default));
        Assert.Equal(0, await app.Run(() => DB.Table("job_batches").Count()));
        Assert.Equal(["a", "b c", "d e", ""], Commands.Split("a \"b c\" 'd e' \"\""));
    }
}

[Collection("database")]
public class MaintenanceCommandTest
{
    [Fact]
    public async Task Down_and_up_write_and_remove_the_down_file()
    {
        var app = await TestApp.Create();
        var output = new StringWriter();
        Assert.Equal(0, await Commands.Call(app.Services, ["down", "--with-secret", "--retry=30"], output, output, default));
        Assert.Contains("Bypass it by visiting /", output.ToString());
        Assert.True(await app.Run(() => Maintenance.Active()));

        Assert.Equal(0, await Commands.Call(app.Services, ["up"], output, output, default));
        Assert.False(await app.Run(() => Maintenance.Active()));
        Assert.Contains("Application is now live.", output.ToString());
    }
}
