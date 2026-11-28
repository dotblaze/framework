using Microsoft.Extensions.Configuration;

namespace DotBlaze.Tests;

public enum Tone { Calm, Loud }

[Collection("database")]
public class ClosureCommandTest
{
    static async Task<(int Code, string Output, string Error)> Run(string commandLine)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = await Artisan.Call(commandLine, output, error);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public async Task Inspire_like_Laravel_routes_console()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            Artisan.Command("inspire", (ClosureCommand command) => command.Comment(Inspiring.Quote()))
                .Purpose("Display an inspiring quote");

            var (code, output, _) = await Run("inspire");
            Assert.Equal(0, code);
            Assert.Contains(output.Trim(), Inspiring.All);

            var list = await Run("list");
            Assert.Matches(@"inspire\s+Display an inspiring quote", list.Output);
            Assert.Contains("Display an inspiring quote", (await Run("inspire --help")).Output);
        });
    }

    [Fact]
    public async Task Arguments_options_and_services_fill_parameters_by_name_and_type()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            Artisan.Command("hello {name} {times=1} {--tone=calm} {--dry-run} {--S|suffix=}",
                (ClosureCommand command, string name, int times, Tone tone, bool dryRun, string? suffix, IConfiguration config, CancellationToken stopping) =>
                {
                    var text = tone == Tone.Loud ? name.ToUpperInvariant() : name;
                    for (var i = 0; i < times; i++) command.Line($"Hi {text}{suffix}{(dryRun ? " (dry run)" : "")}");
                    command.Info(config["app:url"] ?? "no url");
                    Assert.False(stopping.IsCancellationRequested);
                    return name == "nobody" ? 3 : 0;
                });

            var (code, output, _) = await Run("hello Ada 2 --tone=loud --dry-run -S !");
            Assert.Equal(0, code);
            Assert.Equal(2, output.Split("Hi ADA! (dry run)").Length - 1);
            Assert.Contains("https://example.test", output);

            Assert.Contains("Hi Ada\n", (await Run("hello Ada")).Output.ReplaceLineEndings("\n"));
            Assert.Equal(3, (await Run("hello nobody")).Code);

            var bad = await Run("hello Ada many");
            Assert.Equal(1, bad.Code);
            Assert.Contains("The argument 'times' must be a valid Int32, got 'many'.", bad.Error);
            Assert.Contains("Usage: hello <name> [times]", bad.Error);
            Assert.Contains("Missing argument 'name'.", (await Run("hello")).Error);
        });
    }

    [Fact]
    public async Task Async_closures_can_call_other_commands_and_fail()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            Artisan.Command("first", (ClosureCommand c) => c.Line("first ran"));
            Artisan.Command("both", async (ClosureCommand c) =>
            {
                await Task.Yield();
                return await c.Call("first") + 10;
            });
            Artisan.Command("boom", async () => { await Task.Yield(); throw new InvalidOperationException("broken"); });

            var (code, output, _) = await Run("both");
            Assert.Equal(10, code);
            Assert.Contains("first ran", output);
            Assert.Equal("broken", (await Assert.ThrowsAsync<InvalidOperationException>(() => Run("boom"))).Message);
        });
    }

    [Fact]
    public async Task Bad_definitions_are_rejected()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            Assert.Contains("must return void, int, Task, or Task<int>",
                Assert.Throws<ArgumentException>(() => Artisan.Command("text", () => "nope")).Message);

            Artisan.Command("needs {name}", (Uri unknown) => 0);
            Assert.Contains("parameter 'unknown' (Uri) is not an argument or option",
                (await Assert.ThrowsAsync<InvalidOperationException>(() => Run("needs x"))).Message);

            Artisan.Command("twice", () => 0);
            Artisan.Command("twice", () => 1);
            Assert.Contains("'twice' is defined twice with Artisan.Command",
                (await Assert.ThrowsAsync<InvalidOperationException>(() => Run("twice"))).Message);
        });
    }
}
