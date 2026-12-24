using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DotBlaze.Boost;

internal sealed record LogEntry(DateTime Time, string Level, string Category, string Message, string? Exception = null, string? Url = null);

/// <summary>
/// Log entries in storage/logs, one JSON object a line. The web server writes them and the MCP server, another process, reads
/// them. A full file moves to <c>.1</c>, so at most two of <see cref="MaxBytes"/> are kept.
/// </summary>
internal sealed class BoostLogs(IHostEnvironment environment, IConfiguration config)
{
    internal const long MaxBytes = 5 * 1024 * 1024;
    readonly Lock gate = new();
    readonly bool record = BoostServiceProvider.IsEnabled(environment, config)
        // The MCP server's own messages are not what the agent is looking for.
        && !Environment.GetCommandLineArgs().Contains("mcp:start");

    public bool Enabled => record;
    string File(string name) => Path.Combine(environment.ContentRootPath, "storage", "logs", name + ".jsonl");

    public void Write(string name, params LogEntry[] entries)
    {
        if (!record) return;
        var file = File(name);
        var lines = string.Concat(entries.Select(e => JsonSerializer.Serialize(e) + "\n"));
        lock (gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                if (new FileInfo(file) is { Exists: true, Length: > MaxBytes }) System.IO.File.Move(file, file + ".1", overwrite: true);
                System.IO.File.AppendAllText(file, lines);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // logging must not break the application
        }
    }

    /// <summary>The newest entries, oldest first.</summary>
    public List<LogEntry> Read(string name, int count, Func<LogEntry, bool>? filter = null)
    {
        var found = new List<LogEntry>();
        foreach (var file in new[] { File(name), File(name) + ".1" })
        {
            if (!System.IO.File.Exists(file)) continue;
            string text;
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream)) text = reader.ReadToEnd();
            foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Reverse())
            {
                LogEntry? entry;
                try { entry = JsonSerializer.Deserialize<LogEntry>(line); } catch (JsonException) { continue; }   // being written
                if (entry is null || filter?.Invoke(entry) == false) continue;
                found.Add(entry);
                if (found.Count == count) { found.Reverse(); return found; }
            }
        }
        found.Reverse();
        return found;
    }
}

[ProviderAlias("Boost")]
internal sealed class BoostLoggerProvider(BoostLogs logs) : ILoggerProvider
{
    public ILogger CreateLogger(string category) => new Logger(logs, category);
    public void Dispose() { }

    sealed class Logger(BoostLogs logs, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level != LogLevel.None && logs.Enabled;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(level)) return;
            var message = formatter(state, exception);
            // Boost's own requests would fill the log.
            if (exception is null && message.Contains("/_dotblaze/boost/", StringComparison.Ordinal)) return;
            logs.Write("app", new LogEntry(DateTime.UtcNow, level.ToString(), category, message, exception?.ToString()));
        }
    }
}

/// <summary>Adds browser.js to HTML pages, and receives what it sends.</summary>
internal sealed class BrowserLogs(BoostLogs logs, IHostEnvironment environment, IConfiguration config) : IStartupFilter
{
    const string Script = "/_dotblaze/boost/browser.js", Endpoint = "/_dotblaze/boost/browser-logs";
    const int MaxBody = 256 * 1024;
    static readonly byte[] Source = Read();

    static byte[] Read()
    {
        using var stream = typeof(BrowserLogs).Assembly.GetManifestResourceStream("browser.js")!;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        if (BoostServiceProvider.IsEnabled(environment, config) && config.GetValue("boost:browser_logs", true)) app.Use(Handle);
        next(app);
    };

    async Task Handle(HttpContext context, RequestDelegate next)
    {
        var request = context.Request;
        if (request.Path == Script)
        {
            context.Response.ContentType = "text/javascript; charset=utf-8";
            await context.Response.Body.WriteAsync(Source);
        }
        else if (request.Path == Endpoint && HttpMethods.IsPost(request.Method)) await Receive(context);
        // Only pages the browser opens: not fragments, streams, downloads, or API responses.
        else if (HttpMethods.IsGet(request.Method) && request.Headers.Accept.ToString().StartsWith("text/html", StringComparison.Ordinal)) await Inject(context, next);
        else await next(context);
    }

    async Task Receive(HttpContext context)
    {
        var request = context.Request;
        // Another site must not be able to put text in front of the agent.
        if (request.Headers.Origin.ToString() != $"{request.Scheme}://{request.Host}" || request.ContentLength is null or > MaxBody)
        { context.Response.StatusCode = StatusCodes.Status400BadRequest; return; }
        try
        {
            var entries = await JsonSerializer.DeserializeAsync<Entry[]>(request.Body, JsonSerializerOptions.Web, context.RequestAborted) ?? [];
            if (entries.Length > 0) logs.Write("browser", [.. entries.Take(50).Select(e => new LogEntry(DateTime.UtcNow, e.Level ?? "log", "browser", e.Message ?? "", Url: e.Url))]);
            context.Response.StatusCode = StatusCodes.Status204NoContent;
        }
        catch (JsonException) { context.Response.StatusCode = StatusCodes.Status400BadRequest; }
    }

    sealed record Entry(string? Level, string? Message, string? Url);

    /// <summary>Adds the script after an HTML page. Browsers accept it behind the closing tag, so nothing has to be buffered.</summary>
    static async Task Inject(HttpContext context, RequestDelegate next)
    {
        var response = context.Response;
        var html = false;
        // Registered first, so it runs last: the headers are final.
        response.OnStarting(() =>
        {
            html = IsPage(response);
            if (html) response.ContentLength = null;
            return Task.CompletedTask;
        });
        await next(context);
        if (!IsPage(response)) return;
        await response.StartAsync();
        if (html) await response.WriteAsync($"\n<script src=\"{Script}\"></script>", context.RequestAborted);
    }

    static bool IsPage(Microsoft.AspNetCore.Http.HttpResponse response) => response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true
        && response.Headers.ContentEncoding.Count == 0 && response.StatusCode is not (204 or 304);
}
