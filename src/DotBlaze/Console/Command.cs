using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace DotBlaze;

/// <summary>
/// Console command, like a Laravel Artisan command. Commands in the application assembly are discovered
/// automatically and run with <c>dotblaze &lt;name&gt;</c> or <c>dotnet run -- &lt;name&gt;</c>.
/// The constructor may take services from DI; facades and models work inside <see cref="Handle"/>.
/// </summary>
public abstract class Command
{
    /// <summary>
    /// Name, arguments, and options, e.g. <c>"mail:send {user} {email? : Override address} {--queue=default} {--F|force}"</c>.
    /// <c>{arg}</c> required, <c>{arg?}</c> optional, <c>{arg=x}</c> default; <c>{--flag}</c> boolean, <c>{--opt=}</c> takes a value,
    /// <c>{--opt=x}</c> with default; <c>{--F|force}</c> adds a one-letter shortcut; <c>: text</c> describes it.
    /// </summary>
    public abstract string Signature { get; }
    public virtual string Description => "";

    /// <summary>Exit code: 0 for success.</summary>
    public abstract Task<int> Handle();

    Dictionary<string, string?> arguments = [];
    Dictionary<string, string?> options = [];
    TextWriter output = System.Console.Out, error = System.Console.Error;

    /// <summary>Cancelled on Ctrl+C or SIGTERM. Long-running commands should stop when it fires.</summary>
    protected CancellationToken Stopping { get; private set; }

    protected string? Argument(string name) => arguments.GetValueOrDefault(name);
    protected string? Option(string name) => options.GetValueOrDefault(name);
    /// <summary>True when a boolean option was passed (e.g. <c>--force</c>).</summary>
    protected bool Flag(string name) => options.GetValueOrDefault(name) is { } v && v != "false";

    /// <summary>Run another command, like Laravel's <c>$this->call()</c>: <c>await Call("cache:clear redis")</c>. Returns its exit code.</summary>
    protected Task<int> Call(string commandLine) => Commands.Call(ServiceScope.Current, Commands.Split(commandLine), output, error, Stopping);

    /// <summary>The command's output writer.</summary>
    protected TextWriter Out => output;

    protected CommandConsole IO { get; private set; } = null!;
    protected Task<string> Ask(string question, string? fallback = null, Func<string, bool>? valid = null) => IO.Ask(question, fallback, valid);
    protected Task<bool> Confirm(string question) => IO.Confirm(question);
    protected Task<string> Select(string question, params string[] choices) => IO.Select(question, choices);
    protected void Table(string[] headers, IEnumerable<string[]> rows) => IO.Table(headers, rows);
    protected CommandProgress Progress(string label, int? total = null) => IO.Progress(label, total);

    protected internal void Line(string text = "") => output.WriteLine(text);
    protected void Info(string text) => output.WriteLine(text);
    protected void Error(string text) => error.WriteLine(text);

    internal void Bind(Dictionary<string, string?> args, Dictionary<string, string?> opts, TextWriter @out, TextWriter err, CancellationToken stopping)
    {
        arguments = args;
        options = opts;
        output = @out;
        error = err;
        Stopping = stopping;
        IO = new CommandConsole(Console.IsInputRedirected || Environment.GetEnvironmentVariable("CI") is "true" or "1"
            || CommandConsole.Batch.Value ? null : Console.In, output, stopping,
            Console.IsOutputRedirected ? 80 : Console.WindowWidth, !Console.IsOutputRedirected && output == Console.Out);
    }
}

internal sealed record CommandParameter(string Name, string? Shortcut, bool Required, bool IsFlag, string? Default, string Description);

internal sealed partial record CommandSignature(string Name, List<CommandParameter> Arguments, List<CommandParameter> Options)
{
    public static CommandSignature Parse(string signature)
    {
        var name = signature.Split('{', 2)[0].Trim();
        if (name.Length == 0) throw new InvalidOperationException($"Command signature '{signature}' has no name.");

        List<CommandParameter> arguments = [], options = [];
        foreach (Match m in Parameter().Matches(signature))
        {
            var parts = m.Groups[1].Value.Split(" : ", 2);
            var spec = parts[0].Trim();
            var description = parts.Length > 1 ? parts[1].Trim() : "";

            if (spec.StartsWith("--"))
            {
                spec = spec[2..];
                string? shortcut = null;
                var bar = spec.IndexOf('|');
                if (bar > 0) { shortcut = spec[..bar]; spec = spec[(bar + 1)..]; }
                var eq = spec.IndexOf('=');
                options.Add(eq < 0
                    ? new CommandParameter(spec, shortcut, false, true, null, description)
                    : new CommandParameter(spec[..eq], shortcut, false, false, spec[(eq + 1)..] is { Length: > 0 } d ? d : null, description));
            }
            else
            {
                var eq = spec.IndexOf('=');
                if (eq >= 0) arguments.Add(new CommandParameter(spec[..eq], null, false, false, spec[(eq + 1)..], description));
                else if (spec.EndsWith('?')) arguments.Add(new CommandParameter(spec[..^1], null, false, false, null, description));
                else arguments.Add(new CommandParameter(spec, null, true, false, null, description));
            }
        }
        return new CommandSignature(name, arguments, options);
    }

    /// <summary>Bind command-line tokens; returns an error message for bad input.</summary>
    public string? Bind(string[] tokens, out Dictionary<string, string?> args, out Dictionary<string, string?> opts)
    {
        args = Arguments.ToDictionary(a => a.Name, a => a.Default);
        opts = Options.ToDictionary(o => o.Name, o => o.Default);
        var positional = 0;

        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            if (token.StartsWith('-') && token.Length > 1)
            {
                var body = token.StartsWith("--") ? token[2..] : token[1..];
                var eq = body.IndexOf('=');
                var key = eq < 0 ? body : body[..eq];
                var option = Options.FirstOrDefault(o => o.Name == key || o.Shortcut == key);
                if (option is null) return $"Unknown option '{token}'.";

                if (option.IsFlag)
                {
                    if (eq >= 0) return $"Option '--{option.Name}' does not take a value.";
                    opts[option.Name] = "true";
                }
                else if (eq >= 0) opts[option.Name] = body[(eq + 1)..];
                else if (i + 1 < tokens.Length && !tokens[i + 1].StartsWith('-')) opts[option.Name] = tokens[++i];
                else return $"Option '--{option.Name}' needs a value.";
                continue;
            }

            if (positional >= Arguments.Count) return $"Unexpected argument '{token}'.";
            args[Arguments[positional++].Name] = token;
        }

        var missing = Arguments.Skip(positional).FirstOrDefault(a => a.Required);
        return missing is null ? null : $"Missing argument '{missing.Name}'.";
    }

    public string Usage()
    {
        var parts = new List<string> { Name };
        parts.AddRange(Arguments.Select(a => a.Required ? $"<{a.Name}>" : $"[{a.Name}]"));
        if (Options.Count > 0) parts.Add("[options]");
        var lines = new List<string> { "Usage: " + string.Join(" ", parts) };
        foreach (var a in Arguments.Where(a => a.Description.Length > 0)) lines.Add($"  {a.Name,-22} {a.Description}");
        foreach (var o in Options)
        {
            var flag = (o.Shortcut is null ? "    " : $"-{o.Shortcut}, ") + "--" + o.Name + (o.IsFlag ? "" : "=");
            lines.Add($"  {flag,-22} {o.Description}{(o.Default is null ? "" : $" [default: {o.Default}]")}");
        }
        return string.Join(Environment.NewLine, lines);
    }

    [GeneratedRegex(@"\{([^}]*)\}")]
    private static partial Regex Parameter();
}

/// <summary>Finds and runs commands: the built-in ones plus those in the application assembly.</summary>
internal static class Commands
{
    // Any first argument that is not an option (--x, x=y) is a command, so typos report an error
    // instead of quietly starting the web server.
    public static bool IsCommand(string[] args) =>
        args.Length > 0 && !args[0].StartsWith('-') && !args[0].Contains('=');

    public static async Task<int> Run(IServiceProvider services, string[] args, TextWriter? output = null, TextWriter? error = null)
    {
        output ??= System.Console.Out;
        error ??= System.Console.Error;

        using var stop = new CancellationTokenSource();
        ConsoleCancelEventHandler onCancel = (_, e) => { e.Cancel = true; stop.Cancel(); };
        System.Console.CancelKeyPress += onCancel;
        // systemd and Docker stop processes with SIGTERM: let long-running commands finish their current work, like Ctrl+C.
        using var sigterm = System.Runtime.InteropServices.PosixSignalRegistration.Create(
            System.Runtime.InteropServices.PosixSignal.SIGTERM, context => { context.Cancel = true; stop.Cancel(); });
        try { return await Call(services, args, output, error, stop.Token); }
        finally { System.Console.CancelKeyPress -= onCancel; }
    }

    /// <summary>Run a command in-process (from code, the scheduler, or another command). Each run gets its own service scope.</summary>
    internal static async Task<int> Call(IServiceProvider services, string[] args, TextWriter output, TextWriter error, CancellationToken stopping)
    {
        stopping.ThrowIfCancellationRequested();
        if (args.Length == 0) throw new ArgumentException("A command name is required.", nameof(args));
        var all = Discover(services.GetRequiredService<AppAssembly>(), services.GetService<ClosureCommands>());
        if (args[0] is "list")
        {
            // Commands without a "group:" prefix first, then each group under its own header.
            foreach (var group in all.Values.GroupBy(c => c.Signature.Name.Contains(':') ? c.Signature.Name.Split(':')[0] : "")
                         .OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                if (group.Key.Length > 0) output.WriteLine($" {group.Key}");
                foreach (var command in group.OrderBy(c => c.Signature.Name, StringComparer.Ordinal)) output.WriteLine($"  {command.Signature.Name,-20} {command.Description}");
            }
            return 0;
        }

        if (!all.TryGetValue(args[0], out var entry))
        {
            error.WriteLine($"Unknown command '{args[0]}'. Run `dotblaze list` (or `dotnet run -- list`) to see the commands.");
            return 1;
        }

        var tokens = args[1..];
        var batch = tokens.Contains("--no-interaction");
        if (batch) tokens = tokens.Where(t => t != "--no-interaction").ToArray();
        if (tokens is ["--help"] or ["-h"])
        {
            if (entry.Description.Length > 0) output.WriteLine(entry.Description);
            output.WriteLine(entry.Signature.Usage());
            return 0;
        }

        var problem = entry.Signature.Bind(tokens, out var arguments, out var options);
        if (problem is not null)
        {
            error.WriteLine(problem);
            error.WriteLine(entry.Signature.Usage());
            return 1;
        }

        var code = 0;
        var metadata = Context.Snapshot();
        await ServiceScope.Run(services, async () =>
        {
            using var context = Context.Scope(metadata);
            var command = entry.Closure is { } closure ? new ClosureCommand(closure) : (Command)ActivatorUtilities.CreateInstance(ServiceScope.Current, entry.Type);
            if (batch) CommandConsole.Batch.Value = true;
            command.Bind(arguments, options, output, error, stopping);
            Instrumentation.Emit(() => new CommandStarting(args[0], tokens));
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            try { code = await command.Handle(); }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested) { code = 130; }
            catch (CommandInputException e)
            {
                code = 1;
                error.WriteLine(e.Message);
                error.WriteLine(entry.Signature.Usage());
            }
            catch { code = 1; throw; }
            finally { Instrumentation.Emit(() => new CommandFinished(args[0], tokens, code, System.Diagnostics.Stopwatch.GetElapsedTime(started))); }
        });
        return code;
    }

    /// <summary>Split a command line into arguments, honouring "double" and 'single' quotes.</summary>
    internal static string[] Split(string commandLine)
    {
        var parts = new List<string>();
        var current = new System.Text.StringBuilder();
        char? quote = null;
        var any = false;
        foreach (var c in commandLine)
        {
            if (quote is not null)
            {
                if (c == quote) quote = null; else current.Append(c);
            }
            else if (c is '"' or '\'') { quote = c; any = true; }
            else if (char.IsWhiteSpace(c))
            {
                if (current.Length > 0 || any) { parts.Add(current.ToString()); current.Clear(); any = false; }
            }
            else current.Append(c);
        }
        if (current.Length > 0 || any) parts.Add(current.ToString());
        return [.. parts];
    }

    internal sealed record Entry(Type Type, CommandSignature Signature, string Description, ClosureCommandDefinition? Closure = null);

    internal static Dictionary<string, Entry> Discover(AppAssembly app, ClosureCommands? closures = null)
    {
        var types = typeof(Command).Assembly.GetTypes().Concat(app.Assemblies.SelectMany(a => a.GetTypes()))
            .Where(t => t is { IsAbstract: false, IsClass: true } && t.IsSubclassOf(typeof(Command)) && t != typeof(ClosureCommand))
            .Distinct();
        var result = new Dictionary<string, Entry>();
        foreach (var type in types)
        {
            // Read Signature without running the constructor (it may need services we do not want to build just to list).
            var probe = (Command)RuntimeHelpers.GetUninitializedObject(type);
            var signature = CommandSignature.Parse(probe.Signature);
            if (!result.TryAdd(signature.Name, new Entry(type, signature, probe.Description)))
                throw new InvalidOperationException($"Command '{signature.Name}' is defined twice: {result[signature.Name].Type.FullName} and {type.FullName}.");
        }
        foreach (var closure in closures?.All ?? [])
            if (!result.TryAdd(closure.Parsed.Name, new Entry(typeof(ClosureCommand), closure.Parsed, closure.Description, closure)))
                throw new InvalidOperationException(result[closure.Parsed.Name].Closure is null
                    ? $"Command '{closure.Parsed.Name}' is defined twice: {result[closure.Parsed.Name].Type.FullName} and Artisan.Command(\"{closure.Parsed.Name}\")."
                    : $"Command '{closure.Parsed.Name}' is defined twice with Artisan.Command.");
        return result;
    }
}
