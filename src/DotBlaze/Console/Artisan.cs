namespace DotBlaze;

/// <summary>Run application commands in-process, in their own service scope.</summary>
public static class Artisan
{
    /// <summary>
    /// Define a command with a closure, like Laravel's <c>Artisan::command()</c>, usually in <c>routes/console.cs</c>:
    /// <code>
    /// Artisan.Command("inspire", (ClosureCommand command) =&gt; command.Comment(Inspiring.Quote()))
    ///     .Purpose("Display an inspiring quote");
    /// </code>
    /// The signature uses the same syntax as <see cref="Command.Signature"/>. The closure's parameters are filled by type and name:
    /// <see cref="ClosureCommand"/> for output and input, arguments and options by name, <see cref="CancellationToken"/>, and services.
    /// It returns nothing, an exit code, a <see cref="Task"/>, or a <see cref="Task{Int32}"/>.
    /// </summary>
    public static ClosureCommandDefinition Command(string signature, Delegate handler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signature);
        ArgumentNullException.ThrowIfNull(handler);
        return Facade.Resolve<ClosureCommands>().Add(new ClosureCommandDefinition(signature, handler));
    }

    public static Task<int> Call(string commandLine, TextWriter? output = null, TextWriter? error = null, CancellationToken cancellation = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandLine);
        return Call(Commands.Split(commandLine), output, error, cancellation);
    }

    public static Task<int> Call(string[] arguments, TextWriter? output = null, TextWriter? error = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (arguments.Length == 0 || string.IsNullOrWhiteSpace(arguments[0]))
            throw new ArgumentException("A command name is required.", nameof(arguments));
        cancellation.ThrowIfCancellationRequested();
        return Commands.Call(ServiceScope.Current, arguments, output ?? System.Console.Out, error ?? System.Console.Error, cancellation);
    }
}
