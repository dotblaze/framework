using DotBlaze.Tinker;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

[Collection("database")]
public class TinkerTest
{
    [Fact]
    public async Task Evaluates_expressions_keeps_state_and_reaches_the_database()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var tinker = new TinkerSession(ServiceScope.Current.GetRequiredService<AppAssembly>());
            Assert.Contains("DotBlaze.Tests", tinker.Imports);   // the app's namespaces are imported

            Assert.Equal(new TinkerResult(true, ""), await tinker.Evaluate("var x = 2;"));
            Assert.Equal(new TinkerResult(true, "42"), await tinker.Evaluate("x * 21"));
            Assert.Equal(new TinkerResult(true, "\"Ada\""), await tinker.Evaluate("\"Ada\""));
            Assert.Equal(new TinkerResult(true, "null"), await tinker.Evaluate("(string?)null"));

            Assert.Equal(new TinkerResult(true, "0"), await tinker.Evaluate("await Author.Query().Count()"));
            var created = await tinker.Evaluate("""await Author.Create(new { Name = "From Tinker", Password = "secret-pass" })""");
            Assert.True(created.Success, created.Output);
            Assert.Contains("\"name\": \"From Tinker\"", created.Output);   // models print as JSON
            Assert.DoesNotContain("secret-pass", created.Output);
            Assert.Equal(1, await Author.Query().Count());

            var error = await tinker.Evaluate("undefinedThing + 1");
            Assert.False(error.Success);
            Assert.Contains("undefinedThing", error.Output);

            var thrown = await tinker.Evaluate("""throw new InvalidOperationException("boom");""");
            Assert.Equal(new TinkerResult(false, "InvalidOperationException: boom"), thrown);
            Assert.Equal(new TinkerResult(true, "2"), await tinker.Evaluate("x"));   // state survives errors
        });
    }

    [Theory]
    [InlineData("1 + 1", true)]
    [InlineData("if (true) {", false)]
    [InlineData("var list = new[] {\n 1,", false)]
    [InlineData("class Box { public int Size; }", true)]
    public void Knows_when_code_needs_more_lines(string code, bool complete) => Assert.Equal(complete, TinkerSession.IsComplete(code));

    [Fact]
    public async Task The_command_runs_code_with_execute()
    {
        var app = await TestApp.Create();
        var output = new StringWriter();
        var error = new StringWriter();
        Assert.Equal(0, await Commands.Run(app.Services, ["tinker", "--execute=await Author.Query().Count() + 40"], output, error));
        Assert.Equal("= 40", output.ToString().Trim());

        Assert.Equal(1, await Commands.Run(app.Services, ["tinker", "--execute=nope()"], output, error));
        Assert.Contains("nope", error.ToString());
    }
}
