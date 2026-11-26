namespace DotBlaze.Tests;

[Collection("database")]
public class CommandsTest
{
    [Theory]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "--urls=http://localhost:5000" }, false)]
    [InlineData(new[] { "migrate" }, true)]
    [InlineData(new[] { "migrat" }, true)]   // a typo is reported, not run as a web server
    public void Detects_commands(string[] args, bool expected) => Assert.Equal(expected, Commands.IsCommand(args));

    [Fact]
    public async Task Unknown_command_and_bad_retry_arguments_exit_with_1()
    {
        var app = await TestApp.Create();
        Assert.Equal(1, await Commands.Run(app.Services, ["migrat"]));
        Assert.Equal(1, await Commands.Run(app.Services, ["queue:retry"]));
        Assert.Equal(0, await Commands.Run(app.Services, ["queue:retry", "all"]));
        Assert.Equal(0, await Commands.Run(app.Services, ["db:seed"]));
    }

    [Fact]
    public void Parses_and_binds_signatures()
    {
        var sig = CommandSignature.Parse("mail:send {user} {email? : Override} {count=3} {--queue=default} {--delay=} {--F|force}");
        Assert.Equal("mail:send", sig.Name);
        Assert.Null(sig.Bind(["7", "-F", "--delay", "5"], out var args, out var opts));
        Assert.Equal("7", args["user"]);
        Assert.Null(args["email"]);
        Assert.Equal("3", args["count"]);
        Assert.Equal("default", opts["queue"]);
        Assert.Equal("5", opts["delay"]);
        Assert.Equal("true", opts["force"]);

        Assert.Null(sig.Bind(["7", "a@b.c", "9", "--queue=mail"], out args, out opts));
        Assert.Equal(("a@b.c", "9", "mail"), (args["email"], args["count"], opts["queue"]));

        Assert.Equal("Missing argument 'user'.", sig.Bind([], out _, out _));
        Assert.Equal("Unknown option '--nope'.", sig.Bind(["7", "--nope"], out _, out _));
        Assert.Equal("Option '--force' does not take a value.", sig.Bind(["7", "--force=1"], out _, out _));
        Assert.Equal("Option '--delay' needs a value.", sig.Bind(["7", "--delay"], out _, out _));
        Assert.Equal("Unexpected argument 'x'.", sig.Bind(["7", "a", "1", "x"], out _, out _));
    }

    [Fact]
    public async Task Runs_application_commands_with_arguments()
    {
        var app = await TestApp.Create();
        var output = new StringWriter();
        Assert.Equal(0, await Commands.Run(app.Services, ["greet", "Ada", "--shout"], output));
        Assert.Equal("HELLO ADA", output.ToString().Trim());

        output = new StringWriter();
        Assert.Equal(0, await Commands.Run(app.Services, ["list"], output));
        Assert.Contains("greet", output.ToString());
        Assert.Contains("migrate:fresh", output.ToString());
    }
}

public class GreetCommand : Command
{
    public override string Signature => "greet {name} {--shout}";
    public override string Description => "Say hello";

    public override Task<int> Handle()
    {
        var text = $"Hello {Argument("name")}";
        Line(Flag("shout") ? text.ToUpperInvariant() : text);
        return Task.FromResult(0);
    }
}
