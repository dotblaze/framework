namespace DotBlaze.Tests;

[Collection("database")]
public class ProcessTest
{
    [Fact]
    public async Task Runs_commands_with_output_input_env_path_and_timeout()
    {
        if (OperatingSystem.IsWindows()) return;
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var hello = await Process.Run("echo hello");
            Assert.True(hello.Successful());
            Assert.Equal("hello\n", hello.Output());

            var failed = await Process.Run("echo oops 1>&2; exit 3");
            Assert.Equal(3, failed.ExitCode);
            Assert.True(failed.SeeInErrorOutput("oops"));
            Assert.Contains("exit code 3", Assert.Throws<ProcessFailedException>(() => failed.Throw()).Message);

            Assert.Equal("typed\n", (await Process.Input("typed\n").Run("cat")).Output());
            Assert.Equal("hi Ali\n", (await Process.Env(new { GREETING = "hi Ali" }).Run("echo $GREETING")).Output());
            var dir = Directory.CreateTempSubdirectory().FullName;
            Assert.Equal(dir, (await Process.Path(dir).Run("pwd")).Output().Trim());
            Assert.Equal("a b\n", (await Process.Run("echo", ["a b"])).Output());   // no shell: one argument

            var lines = new List<string>();
            await Process.Run("printf 'x\\ny\\n'", (type, line) => lines.Add(type + ":" + line));
            Assert.Equal(["out:x", "out:y"], lines);

            await Assert.ThrowsAsync<ProcessTimedOutException>(() => Process.Timeout(1).Run("sleep 5"));

            var running = Process.Start("sleep 0.2; echo done");
            Assert.True(running.Running());
            Assert.Equal("done\n", (await running.Wait()).Output());
        });
    }

    [Fact]
    public async Task Fake_records_commands_and_answers_with_stubs()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var fake = Process.Fake(new() { ["git log*"] = Process.Result("abc123 first commit"), ["npm *"] = Process.Result(errorOutput: "boom", exitCode: 1) });
            Assert.Equal("abc123 first commit", (await Process.Run("git log --oneline")).Output());
            Assert.True((await Process.Path("/app").Run("npm run build")).Failed());
            Assert.True((await Process.Run("anything")).Successful());

            fake.AssertRan("git log --oneline");
            fake.AssertRan(p => p.Command == "npm run build" && p.Directory == "/app");
            fake.AssertNotRan("rm -rf /");
            fake.AssertRanTimes("anything", 1);
            Assert.Throws<InvalidOperationException>(() => fake.AssertNothingRan());
        });
    }
}
