namespace DotBlaze;

/// <summary>Laravel-style logging on top of ILogger. Channel = .NET logger category.</summary>
public static class Log
{
    public const string DefaultChannel = "App";

    public static LogChannel Channel(string name) => new(Facade.Resolve<ILoggerFactory>().CreateLogger(name));

    public static void Debug(string message, params object?[] args) => Channel(DefaultChannel).Debug(message, args);
    public static void Info(string message, params object?[] args) => Channel(DefaultChannel).Info(message, args);
    public static void Warning(string message, params object?[] args) => Channel(DefaultChannel).Warning(message, args);
    public static void Error(string message, params object?[] args) => Channel(DefaultChannel).Error(message, args);
    public static void Error(Exception exception, string message, params object?[] args) => Channel(DefaultChannel).Error(exception, message, args);
    public static void Critical(string message, params object?[] args) => Channel(DefaultChannel).Critical(message, args);

    /// <summary>Replace the logger with a recorder for tests. See <see cref="LogFake.AssertLogged"/>.</summary>
    public static LogFake Fake()
    {
        var fake = new LogFake();
        Facade.Swap<ILoggerFactory>(fake);
        return fake;
    }
}

public sealed class LogChannel(ILogger logger)
{
    public void Debug(string message, params object?[] args) => logger.LogDebug(message, args);
    public void Info(string message, params object?[] args) => logger.LogInformation(message, args);
    public void Warning(string message, params object?[] args) => logger.LogWarning(message, args);
    public void Error(string message, params object?[] args) => logger.LogError(message, args);
    public void Error(Exception exception, string message, params object?[] args) => logger.LogError(exception, message, args);
    public void Critical(string message, params object?[] args) => logger.LogCritical(message, args);
}

public sealed record LogEntry(string Channel, LogLevel Level, string Message, Exception? Exception)
{
    public IReadOnlyDictionary<string, System.Text.Json.JsonElement> Context { get; init; } = new Dictionary<string, System.Text.Json.JsonElement>();
}

public sealed class LogFake : ILoggerFactory
{
    readonly List<LogEntry> entries = [];

    public IReadOnlyList<LogEntry> Entries { get { lock (entries) return [.. entries]; } }

    public void AssertLogged(Func<LogEntry, bool> predicate)
    {
        if (!Entries.Any(predicate))
            throw new InvalidOperationException(
                $"No matching log. Recorded logs: [{string.Join("; ", Entries.Select(e => $"{e.Level} {e.Message}"))}]");
    }

    public void AssertNothingLogged()
    {
        if (Entries.Count > 0) throw new InvalidOperationException($"Expected no logs, but {Entries.Count} were recorded.");
    }

    public ILogger CreateLogger(string categoryName) => new Recorder(this, categoryName);
    public void AddProvider(ILoggerProvider provider) { }
    public void Dispose() { }

    sealed class Recorder(LogFake owner, string channel) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (owner.entries) owner.entries.Add(new LogEntry(channel, level, formatter(state, exception), exception) { Context = DotBlaze.Context.All() });
        }
    }
}
