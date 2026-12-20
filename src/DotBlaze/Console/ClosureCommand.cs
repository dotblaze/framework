using System.Globalization;
using System.Reflection;

namespace DotBlaze;

/// <summary>
/// A command defined with a closure in <c>routes/console.cs</c>, like Laravel's <c>Artisan::command()</c>.
/// Returned by <see cref="Artisan.Command"/>; describe it with <see cref="Purpose"/>.
/// </summary>
public sealed class ClosureCommandDefinition
{
    internal ClosureCommandDefinition(string signature, Delegate handler)
    {
        Signature = signature;
        Handler = handler;
        Parsed = CommandSignature.Parse(signature);
        foreach (var parameter in handler.Method.GetParameters())
            if (parameter.ParameterType.IsByRef || parameter.IsOut)
                throw new ArgumentException($"Command '{Parsed.Name}': the closure's parameter '{parameter.Name}' cannot be ref or out.", nameof(handler));
        var returns = handler.Method.ReturnType;
        if (returns != typeof(void) && returns != typeof(int) && returns != typeof(Task) && returns != typeof(Task<int>))
            throw new ArgumentException($"Command '{Parsed.Name}': the closure must return void, int, Task, or Task<int> (the exit code), not {returns.Name}.", nameof(handler));
    }

    internal string Signature { get; }
    internal CommandSignature Parsed { get; }
    internal Delegate Handler { get; }
    internal string Description { get; private set; } = "";

    /// <summary>The description shown by <c>dotblaze list</c> and <c>--help</c>, like Laravel's <c>-&gt;purpose()</c>.</summary>
    public ClosureCommandDefinition Purpose(string description)
    {
        Description = description;
        return this;
    }

    /// <summary>Same as <see cref="Purpose"/>.</summary>
    public ClosureCommandDefinition Describe(string description) => Purpose(description);
}

/// <summary>
/// The running closure command, Laravel's <c>$this</c> inside <c>Artisan::command()</c>: take it as a closure parameter to read
/// input and write output. <c>Artisan.Command("inspire", (ClosureCommand command) =&gt; command.Info(Inspiring.Quote()))</c>.
/// </summary>
public sealed class ClosureCommand : Command
{
    readonly ClosureCommandDefinition definition;

    internal ClosureCommand(ClosureCommandDefinition definition) => this.definition = definition;

    public override string Signature => definition.Signature;
    public override string Description => definition.Description;
    public new CommandConsole IO => base.IO;

    public new string? Argument(string name) => base.Argument(name);
    public new string? Option(string name) => base.Option(name);
    public new bool Flag(string name) => base.Flag(name);
    public new Task<int> Call(string commandLine) => base.Call(commandLine);
    public new TextWriter Out => base.Out;
    public new CancellationToken Stopping => base.Stopping;
    public new void Line(string text = "") => base.Line(text);
    public new void Info(string text) => base.Info(text);
    public new void Error(string text) => base.Error(text);
    /// <summary>Laravel's <c>$this-&gt;comment()</c>: a line of output.</summary>
    public void Comment(string text) => base.Info(text);

    /// <summary>
    /// Invokes the closure. Its parameters are filled by type and name: <see cref="ClosureCommand"/> (or <see cref="Command"/>) is this
    /// command, <see cref="CancellationToken"/> is <see cref="Stopping"/>, a name matching an argument or option gets its value
    /// (converted to the parameter's type; <c>--dry-run</c> fills <c>dryRun</c>), and anything else comes from dependency injection.
    /// </summary>
    public override async Task<int> Handle()
    {
        var parameters = definition.Handler.Method.GetParameters();
        var values = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++) values[i] = Resolve(parameters[i]);

        object? result;
        try { result = definition.Handler.DynamicInvoke(values); }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw;
        }
        switch (result)
        {
            case Task<int> code: return await code;
            case Task task: await task; return 0;
            case int code: return code;
            default: return 0;
        }
    }

    object? Resolve(ParameterInfo parameter)
    {
        var type = parameter.ParameterType;
        if (type == typeof(ClosureCommand) || type == typeof(Command)) return this;
        if (type == typeof(CancellationToken)) return Stopping;

        var key = Key(parameter.Name!);
        if (definition.Parsed.Arguments.FirstOrDefault(a => Key(a.Name) == key) is { } argument)
            return Convert(base.Argument(argument.Name), parameter, $"argument '{argument.Name}'");
        if (definition.Parsed.Options.FirstOrDefault(o => Key(o.Name) == key) is { } option)
            return option.IsFlag && (Nullable.GetUnderlyingType(type) ?? type) == typeof(bool)
                ? base.Flag(option.Name)
                : Convert(base.Option(option.Name), parameter, $"option '--{option.Name}'");

        return ServiceScope.Current.GetService(type)
            ?? (parameter.HasDefaultValue ? parameter.DefaultValue
                : throw new InvalidOperationException(
                    $"Command '{definition.Parsed.Name}': the closure's parameter '{parameter.Name}' ({type.Name}) is not an argument or option of the signature, and no service of that type is registered."));
    }

    object? Convert(string? value, ParameterInfo parameter, string what)
    {
        var type = parameter.ParameterType;
        var target = Nullable.GetUnderlyingType(type) ?? type;
        if (value is null)
        {
            if (parameter.HasDefaultValue) return parameter.DefaultValue;
            return target == type && type.IsValueType ? Activator.CreateInstance(type) : null;
        }
        if (target == typeof(string)) return value;
        try
        {
            if (target.IsEnum) return Enum.Parse(target, value, ignoreCase: true);
            return System.Convert.ChangeType(value, target, CultureInfo.InvariantCulture);
        }
        catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException or ArgumentException)
        {
            throw new CommandInputException($"The {what} must be a valid {target.Name}, got '{value}'.");
        }
    }

    static string Key(string name) => name.Replace("-", "").Replace("_", "").ToLowerInvariant();
}

/// <summary>Bad command input found while running the command (for example a value that is not a number); ends it with exit code 1.</summary>
public sealed class CommandInputException(string message) : Exception(message);

/// <summary>Closure commands registered with <see cref="Artisan.Command"/>.</summary>
internal sealed class ClosureCommands
{
    readonly List<ClosureCommandDefinition> definitions = [];
    readonly Lock gate = new();

    public ClosureCommandDefinition Add(ClosureCommandDefinition definition)
    {
        lock (gate) definitions.Add(definition);
        return definition;
    }

    public IReadOnlyList<ClosureCommandDefinition> All
    {
        get { lock (gate) return [.. definitions]; }
    }
}
