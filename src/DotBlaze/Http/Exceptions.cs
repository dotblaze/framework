using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.WebUtilities;

namespace DotBlaze;

/// <summary>
/// An exception that becomes an HTTP error response with <see cref="StatusCode"/>, like Symfony's HttpException in Laravel.
/// Thrown by <c>Abort(404)</c>; HTML requests receive a debug page or an error view, and JSON requests receive <c>{ "message": ... }</c>.
/// </summary>
public class HttpException(int statusCode, string? message = null, IDictionary<string, string>? headers = null, Exception? inner = null)
    : Exception(string.IsNullOrEmpty(message) ? DefaultMessage(statusCode) : message, inner)
{
    public int StatusCode { get; } = statusCode;

    /// <summary>Headers added to the error response (e.g. <c>Retry-After</c>).</summary>
    public IReadOnlyDictionary<string, string> Headers { get; } = new Dictionary<string, string>(headers ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);

    /// <summary>The text Laravel's error pages show for a status: "Not Found", "Page Expired", "Server Error", ...</summary>
    public static string DefaultMessage(int statusCode) => statusCode switch
    {
        419 => "Page Expired",
        429 => "Too Many Requests",
        500 => "Server Error",
        _ => ReasonPhrases.GetReasonPhrase(statusCode) is { Length: > 0 } phrase ? phrase : "Error",
    };
}

/// <summary>An exception that reports itself (Laravel's <c>report()</c> method on an exception).</summary>
public interface IReportableException
{
    /// <summary>Report the exception. Return false to also log it as usual.</summary>
    Task<bool> Report();
}

/// <summary>An exception that renders its own response (Laravel's <c>render()</c> method on an exception).</summary>
public interface IRenderableException
{
    /// <summary>The response for this exception, or null for the default error response.</summary>
    Task<IResult?> Render(HttpContext context);
}

/// <summary>An exception that adds data to its log entry (Laravel's <c>context()</c> method on an exception).</summary>
public interface IExceptionContext
{
    IDictionary<string, object?> Context();
}

/// <summary>Returned by <see cref="Exceptions.Report{T}(Action{T})"/>.</summary>
public sealed class ReportCallback
{
    internal bool StopsDefault { get; private set; }

    /// <summary>Do not log the exception after this callback (Laravel's <c>->stop()</c>).</summary>
    public ReportCallback Stop()
    {
        StopsDefault = true;
        return this;
    }
}

/// <summary>
/// Central exception handling, like Laravel's <c>withExceptions()</c>. Configure it in a provider's <c>Boot</c>:
/// <code>
/// Exceptions.Report&lt;PaymentFailed&gt;(e =&gt; Sentry.Capture(e)).Stop();
/// Exceptions.Render&lt;PaymentFailed&gt;((e, request) =&gt; Exceptions.View("errors/payment", e, 402));
/// Exceptions.DontReport&lt;CouponExpired&gt;();
/// </code>
/// </summary>
public static class Exceptions
{
    static ExceptionHandler Handler => Facade.Resolve<ExceptionHandler>();

    /// <summary>Run <paramref name="callback"/> when an exception of type <typeparamref name="T"/> is reported (logged).</summary>
    public static ReportCallback Report<T>(Action<T> callback) where T : Exception =>
        Handler.AddReporter(typeof(T), e => { callback((T)e); return Task.CompletedTask; });

    /// <inheritdoc cref="Report{T}(Action{T})"/>
    public static ReportCallback Report<T>(Func<T, Task> callback) where T : Exception => Handler.AddReporter(typeof(T), e => callback((T)e));

    /// <summary>Report (log) an exception without stopping the request, like Laravel's <c>report($e)</c>.</summary>
    public static Task Report(Exception exception) => Handler.Report(exception);

    /// <summary>Use this response for exceptions of type <typeparamref name="T"/>; return null for the default response.</summary>
    public static void Render<T>(Func<T, HttpContext, IResult?> callback) where T : Exception =>
        Handler.AddRenderer(typeof(T), (e, context) => Task.FromResult(callback((T)e, context)));

    /// <inheritdoc cref="Render{T}(Func{T, HttpContext, IResult?})"/>
    public static void Render<T>(Func<T, HttpContext, Task<IResult?>> callback) where T : Exception =>
        Handler.AddRenderer(typeof(T), (e, context) => callback((T)e, context));

    /// <summary>Never log exceptions of these types (Laravel's <c>dontReport</c>).</summary>
    public static void DontReport<T>() where T : Exception => Handler.DontReport(typeof(T));

    /// <inheritdoc cref="DontReport{T}"/>
    public static void DontReport(params Type[] types)
    {
        foreach (var type in types) Handler.DontReport(type);
    }

    /// <summary>
    /// Log exceptions that are not logged by default (<see cref="HttpException"/>, <see cref="ModelNotFoundException"/>,
    /// <see cref="AuthorizationException"/>), like Laravel's <c>stopIgnoring</c>.
    /// </summary>
    public static void StopIgnoring<T>() where T : Exception => Handler.StopIgnoring(typeof(T));

    /// <summary>Log exceptions of type <typeparamref name="T"/> at this level instead of Error.</summary>
    public static void Level<T>(LogLevel level) where T : Exception => Handler.SetLevel(typeof(T), level);

    /// <summary>Turn exceptions of type <typeparamref name="T"/> into another exception before they are reported and rendered.</summary>
    public static void Map<T>(Func<T, Exception> map) where T : Exception => Handler.AddMap(typeof(T), e => map((T)e));

    /// <summary>Data added to every exception's log entry (the user id is added already).</summary>
    public static void Context(Func<IDictionary<string, object?>> context) => Handler.AddContext(context);

    /// <summary>Decide when the error response is JSON (default: the request accepts JSON, or is an XMLHttpRequest).</summary>
    public static void ShouldRenderJsonWhen(Func<HttpContext, Exception, bool> when) => Handler.JsonWhen = when;

    /// <summary>A view as an error response, for <see cref="Render{T}(Func{T, HttpContext, IResult?})"/>: <c>Exceptions.View("errors/payment", e, 402)</c>.</summary>
    public static IResult View(string view, object? model = null, int status = StatusCodes.Status500InternalServerError) => new ViewResult(view, model, status);

    sealed class ViewResult(string view, object? model, int status) : IResult
    {
        public async Task ExecuteAsync(HttpContext context)
        {
            var html = await context.RequestServices.GetRequiredService<IViewRenderer>().Render(view, model);
            context.Response.StatusCode = status;
            context.Response.ContentType = "text/html; charset=utf-8";
            await context.Response.WriteAsync(html);
        }
    }
}

/// <summary>Reports (logs) and renders exceptions: the HTTP pipeline, queue workers, and the scheduler use it.</summary>
internal sealed class ExceptionHandler(IConfiguration config, IHostEnvironment env, ILogger<ExceptionHandler> log, IHttpContextAccessor accessor)
{
    readonly Lock gate = new();
    readonly List<(Type Type, Func<Exception, Task> Callback, ReportCallback Options)> reporters = [];
    readonly List<(Type Type, Func<Exception, HttpContext, Task<IResult?>> Callback)> renderers = [];
    readonly List<(Type Type, Func<Exception, Exception> Map)> maps = [];
    readonly List<Func<IDictionary<string, object?>>> contexts = [];
    readonly Dictionary<Type, LogLevel> levels = [];
    readonly HashSet<Type> dontReport = [];
    // Expected errors that Laravel does not log either.
    readonly HashSet<Type> ignored = [typeof(HttpException), typeof(ModelNotFoundException), typeof(AuthorizationException), typeof(LiveException),
        typeof(BadHttpRequestException)];

    internal Func<HttpContext, Exception, bool>? JsonWhen { get; set; }

    /// <summary>
    /// Show exception details (the developer exception page) instead of the error page: <c>app.debug</c> in config,
    /// or true in the Development and Testing environments.
    /// </summary>
    public bool Debug => config.GetValue<bool?>("app:debug") ?? (env.IsDevelopment() || env.IsEnvironment("Testing"));

    internal ReportCallback AddReporter(Type type, Func<Exception, Task> callback)
    {
        var options = new ReportCallback();
        lock (gate) reporters.Add((type, callback, options));
        return options;
    }

    internal void AddRenderer(Type type, Func<Exception, HttpContext, Task<IResult?>> callback) { lock (gate) renderers.Add((type, callback)); }
    internal void AddMap(Type type, Func<Exception, Exception> map) { lock (gate) maps.Add((type, map)); }
    internal void AddContext(Func<IDictionary<string, object?>> context) { lock (gate) contexts.Add(context); }
    internal void SetLevel(Type type, LogLevel level) { lock (gate) levels[type] = level; }
    internal void DontReport(Type type) { lock (gate) dontReport.Add(type); }
    internal void StopIgnoring(Type type) { lock (gate) ignored.Remove(type); }

    T[] Snapshot<T>(List<T> list)
    {
        lock (gate) return [.. list];
    }

    Exception Map(Exception e)
    {
        foreach (var (type, map) in Snapshot(maps))
            if (type.IsInstanceOfType(e)) return map(e);
        return e;
    }

    bool ShouldReport(Exception e)
    {
        lock (gate) return !dontReport.Concat(ignored).Any(t => t.IsInstanceOfType(e));
    }

    /// <summary>
    /// Report an exception: its own <see cref="IReportableException.Report"/>, the <see cref="Exceptions.Report{T}(Action{T})"/>
    /// callbacks, then the log (<paramref name="write"/> replaces the default log entry, e.g. the queue worker's message).
    /// </summary>
    public async Task Report(Exception exception, Action<ILogger, LogLevel>? write = null)
    {
        var e = Map(exception);
        if (!ShouldReport(e)) return;
        Instrumentation.Emit(() => new ExceptionReported(e, LevelFor(e)));
        try
        {
            if (e is IReportableException reportable && await reportable.Report()) return;
            var stop = false;
            foreach (var (type, callback, options) in Snapshot(reporters))
            {
                if (!type.IsInstanceOfType(e)) continue;
                await callback(e);
                stop |= options.StopsDefault;
            }
            if (stop) return;
        }
        catch (Exception failure)
        {
            // A broken reporter (e.g. Sentry is down) must not hide the original exception.
            log.LogError(failure, "Reporting an exception failed");
        }

        var level = LevelFor(e);
        using (log.BeginScope(Context(e)))
        {
            if (write is not null) write(log, level);
            else log.Log(level, e, "{Message}", e.Message);
        }
    }

    LogLevel LevelFor(Exception e)
    {
        lock (gate)
            return levels.Where(l => l.Key.IsInstanceOfType(e)).Select(l => (LogLevel?)l.Value).FirstOrDefault() ?? LogLevel.Error;
    }

    Dictionary<string, object?> Context(Exception e)
    {
        var context = new Dictionary<string, object?>();
        if (accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } userId) context["userId"] = userId;
        foreach (var extra in Snapshot(contexts))
        {
            try { foreach (var (key, value) in extra()) context[key] = value; }
            catch (Exception failure) { log.LogWarning(failure, "An exception context callback failed"); }
        }
        if (e is IExceptionContext own)
            foreach (var (key, value) in own.Context()) context[key] = value;
        return context;
    }

    /// <summary>The middleware that turns exceptions into error responses.</summary>
    public async Task Handle(HttpContext context, Func<Task> next)
    {
        try
        {
            await next();
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            return;   // the client went away: nothing to answer, nothing to report
        }
        catch (Exception exception)
        {
            if (context.Features.Get<RequestExceptionFeature>() is { } feature) feature.Exception = exception;
            var rendered = !context.Response.HasStarted && await Render(context, exception);
            // Not rendered: it goes on to the developer exception page (or the server), which logs it.
            await Report(exception, write: rendered ? null : (_, _) => { });
            if (!rendered) throw;
            return;
        }

        // An error status without a body (no route matched, `return NotFound()`, ...): the error page, like Laravel.
        var response = context.Response;
        if (response.StatusCode is >= 400 and < 600 && !response.HasStarted && response.ContentType is null && response.ContentLength is null
            && !HttpMethods.IsHead(context.Request.Method))
            await Write(context, new HttpException(response.StatusCode));
    }

    /// <summary>Write the response for <paramref name="exception"/>. False to let it through to the developer exception page.</summary>
    internal async Task<bool> Render(HttpContext context, Exception exception)
    {
        var e = Map(exception);
        foreach (var (type, callback) in Snapshot(renderers))
        {
            if (!type.IsInstanceOfType(e) || await callback(e, context) is not { } custom) continue;
            context.Response.Clear();
            await custom.ExecuteAsync(context);
            return true;
        }
        if (e is IRenderableException renderable && await renderable.Render(context) is { } own)
        {
            context.Response.Clear();
            await own.ExecuteAsync(context);
            return true;
        }

        var http = Prepare(e);
        if (http is null && Debug) return false;
        context.Response.Clear();
        await Write(context, http ?? new HttpException(StatusCodes.Status500InternalServerError, inner: e));
        return true;
    }

    /// <summary>Exceptions that stand for an HTTP status (Laravel's prepareException).</summary>
    static HttpException? Prepare(Exception e) => e switch
    {
        HttpException http => http,
        ModelNotFoundException => new HttpException(StatusCodes.Status404NotFound, inner: e),
        AuthorizationException => new HttpException(StatusCodes.Status403Forbidden, e.Message, inner: e),
        LiveException live => new HttpException(live.Status, live.Message, inner: e),
        BadHttpRequestException bad => new HttpException(bad.StatusCode, inner: e),
        _ => null,
    };

    /// <summary>The error response for <paramref name="exception"/>, also outside the full app (middleware unit tests).</summary>
    internal static Task WriteError(HttpContext context, HttpException exception) =>
        context.RequestServices?.GetService<ExceptionHandler>() is { } handler
            ? handler.Write(context, exception)
            : WriteDefault(context, exception, json: context.Request.WantsJson());

    static async Task WriteDefault(HttpContext context, HttpException exception, bool json)
    {
        context.Response.StatusCode = exception.StatusCode;
        foreach (var (name, value) in exception.Headers) context.Response.Headers[name] = value;
        if (json) await context.Response.WriteAsJsonAsync(new { message = exception.Message });
        else
        {
            context.Response.ContentType = "text/html; charset=utf-8";
            await context.Response.WriteAsync(Page(exception));
        }
    }

    /// <summary>
    /// The error response for a status: JSON, the developer exception page in debug mode, or an error view with a built-in fallback.
    /// </summary>
    public async Task Write(HttpContext context, HttpException exception)
    {
        var response = context.Response;
        response.StatusCode = exception.StatusCode;
        foreach (var (name, value) in exception.Headers) response.Headers[name] = value;

        var json = JsonWhen?.Invoke(context, exception.InnerException ?? exception) ?? context.Request.WantsJson();
        if (!json && Debug && context.RequestServices.GetService<DeveloperExceptionPage>() is { } debugPage)
        {
            var origin = exception.StackTrace is null ? exception.InnerException ?? exception : exception;
            await debugPage.Write(context, origin, exception.Message);
            return;
        }

        if (!json && context.RequestServices.GetService<IViewRenderer>() is ViewRenderer views)
        {
            foreach (var view in new[] { $"errors/{exception.StatusCode}", $"errors/{exception.StatusCode / 100}xx" })
            {
                if (!views.Exists(view)) continue;
                try
                {
                    var html = await views.Render(view, exception);
                    response.ContentType = "text/html; charset=utf-8";
                    await response.WriteAsync(html);
                    return;
                }
                catch (Exception failure)
                {
                    log.LogError(failure, "The error view {View} failed to render", view);
                    break;
                }
            }
        }
        await WriteDefault(context, exception, json);
    }

    // Like Laravel's default pages: some statuses always show their name, others show the exception's message.
    static string Page(HttpException e)
    {
        var title = e.StatusCode is 401 or 402 or 404 or 419 or 429 or 500 ? HttpException.DefaultMessage(e.StatusCode) : e.Message;
        var text = WebUtility.HtmlEncode($"{e.StatusCode} | {title}");
        return $$"""
            <!DOCTYPE html>
            <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{{WebUtility.HtmlEncode(title)}}</title>
            <style>body{margin:0;min-height:100vh;display:flex;align-items:center;justify-content:center;font-family:system-ui,sans-serif;color:#374151;background:#f9fafb}
            main{text-align:center;padding:1rem}h1{font-size:1.25rem;font-weight:600}</style></head>
            <body><main><h1>{{text}}</h1></main></body></html>
            """;
    }
}
