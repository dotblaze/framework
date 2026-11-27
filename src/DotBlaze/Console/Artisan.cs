namespace DotBlaze;

/// <summary>Run application commands in-process, in their own service scope.</summary>
public static class Artisan
{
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
