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
}
