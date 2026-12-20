namespace DotBlaze.Tests;

public sealed class CommandConsoleTest
{
    [Fact]
    public async Task Prompts_validate_retry_and_never_accept_in_batch()
    {
        var output = new StringWriter();
        var prompts = new CommandConsole(new StringReader("\nmaybe\ny\n0\n2\n"), output);
        Assert.Equal("Ada", await prompts.Ask("Name", "Ada"));
        Assert.True(await prompts.Confirm("Continue?"));
        Assert.Equal("blue", await prompts.Select("Colour", "red", "blue"));
        Assert.Contains("Invalid choice", output.ToString());
        await Assert.ThrowsAsync<CommandInputException>(() => prompts.Ask("EOF"));
        var batch = new CommandConsole(null, output);
        Assert.False(await batch.Confirm("Delete?"));
        await Assert.ThrowsAsync<CommandInputException>(() => batch.Ask("Required"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new CommandConsole(null, output, new(true)).Ask("Cancel"));
    }

    [Fact]
    public void Unicode_cells_and_progress_render_without_terminal_control_sequences()
    {
        var output = new StringWriter();
        var console = new CommandConsole(null, output, width: 13);
        console.Table(["Name", "Count"], [["東京東京", "3"]]);
        using (var progress = console.Progress("Import", 1)) { progress.Advance(); progress.Complete(); }
        using (var progress = console.Progress("Scan")) progress.Advance(2);
        var log = output.ToString();
        Assert.Contains("東京… | 3", log);
        Assert.Contains("Import: done (1)", log);
        Assert.Contains("Scan: stopped (2)", log);
        Assert.DoesNotContain('\u001b', log);
    }
}
