using System.Diagnostics;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;

namespace DotBlaze;

/// <summary>The HTML presentation of an HTTP error or unhandled exception in debug mode.</summary>
internal sealed class DeveloperExceptionPage(IHostEnvironment environment, ExceptionHandler handler) : IDeveloperPageExceptionFilter
{
    static readonly string Styles = Asset("page.css");
    static readonly string Script = Asset("page.js");
    static readonly string Version = typeof(Application).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
        .InformationalVersion.Split('+')[0] ?? typeof(Application).Assembly.GetName().Version!.ToString();

    public Task HandleExceptionAsync(ErrorContext error, Func<ErrorContext, Task> next)
    {
        var context = error.HttpContext;
        var accept = context.Request.GetTypedHeaders().Accept;
        if (!handler.Debug || accept?.Any(a =>
            a.Quality != 0 && a.MediaType.Equals("text/html", StringComparison.OrdinalIgnoreCase)) != true)
        {
            return next(error);
        }

        return Write(context, error.Exception);
    }

    public Task Write(HttpContext context, Exception error, string? message = null)
    {
        var response = context.Response;
        var html = Render(context, error, message ?? error.Message);
        response.ContentType = "text/html; charset=utf-8";
        response.Headers.CacheControl = "no-store";
        return response.WriteAsync(html, context.RequestAborted);
    }

    string Render(HttpContext context, Exception error, string message)
    {
        var request = context.Request;
        var endpoint = context.GetEndpoint();
        var status = context.Response.StatusCode;
        var reason = status == StatusCodes.Status500InternalServerError
            ? ReasonPhrases.GetReasonPhrase(status)
            : HttpException.DefaultMessage(status);
        var type = error.GetType().Name;
        var address = $"{request.Scheme}://{request.Host}{request.PathBase}{request.Path}";
        var stack = new StackTrace(error, true);
        var frames = stack.GetFrames().Take(128).Select(frame => DebugFrame.From(frame, environment)).ToList();
        var selected = frames.FirstOrDefault(f => f.SourcePath is not null && f.Line > 0) ?? frames.FirstOrDefault(f => f.Application) ?? frames.FirstOrDefault();
        var count = frames.Count < stack.FrameCount ? $"{frames.Count} of {stack.FrameCount}" : stack.FrameCount.ToString();
        var details = Row("Time (UTC)", DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm:ss 'UTC'"))
            + Row("Environment", environment.EnvironmentName)
            + Row("Route", (endpoint as RouteEndpoint)?.RoutePattern.RawText ?? endpoint?.DisplayName ?? "Unmatched")
            + Row("Protocol", request.Protocol)
            + Row("Request ID", context.TraceIdentifier);
        if (request.RouteName() is { } routeName) details += Row("Route name", routeName);
        if (endpoint?.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor>() is { } action)
            details += Row("Action", $"{action.ControllerName}.{action.ActionName}");
        if (endpoint?.Metadata.GetMetadata<RouteMiddlewareMetadata>()?.Middleware is { Length: > 0 } middleware)
            details += Row("Middleware", string.Join(", ", middleware.Select(m => m.Name)));
        // Request values are often credentials. Only display values for known diagnostic headers.
        var headers = string.Concat(request.Headers.Select(h => Row(h.Key, h.Key.ToLowerInvariant() switch
        {
            "accept" or "content-type" or "content-length" or "user-agent" or "host" => h.Value.ToString(),
            _ => "[redacted]"
        })));
        var query = string.Join(", ", request.Query.Keys);
        if (query.Length > 0) details += Row("Query parameters", query);

        return $$"""
            <!doctype html>
            <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="robots" content="noindex,nofollow"><title>{{H(type)}} · DotBlaze</title><style>{{Styles}}</style></head>
            <body><header class="bar"><div class="wrap bar-inner">
              <div class="brand"><span class="brand-mark" aria-hidden="true">☄</span>DotBlaze <span class="divider">/</span> <span class="brand-sub">Exceptions</span></div>
              <div class="tools"><button type="button" id="copy">Copy as Markdown</button>
              <select id="theme" aria-label="Color theme"><option value="system">System</option><option value="light">Light</option><option value="dark">Dark</option></select></div>
            </div></header>
            <main class="wrap">
              <section class="summary" aria-labelledby="message"><div class="status"><strong>{{status}}</strong> {{H(reason)}}</div>
              <p class="exception-type" id="exception-type">{{H(type)}}</p><h1 id="message">{{H(message)}}</h1>
              <div class="request"><div><b id="method">{{H(request.Method)}}</b> <code id="address">{{H(address)}}</code></div>
              <span id="versions">DotBlaze {{H(Version)}} <i>·</i> .NET {{H(System.Environment.Version.ToString())}}</span></div></section>
              <section aria-labelledby="trace-title"><div class="section-head"><h2 id="trace-title">Exception trace</h2>
              <span class="count">{{count}} {{(stack.FrameCount == 1 ? "frame" : "frames")}}</span></div>
              {{Trace(frames, selected)}}
              </section>
              <section aria-labelledby="request-title"><div class="section-head"><h2 id="request-title">Request details</h2></div>
              <div class="details-grid"><div class="card"><h3>Overview</h3><dl>{{details}}</dl></div>
              <div class="card"><h3>Headers</h3>{{(headers.Length > 0 ? $"<dl>{headers}</dl>" : "<p>No headers recorded.</p>")}}</div></div></section>
              <details class="raw"><summary>Raw exception details</summary><pre id="raw-trace">{{H(error.ToString())}}</pre></details>
              <span role="status" id="notice"></span>
            </main><script>{{Script}}</script></body></html>
            """;
    }

    string Trace(List<DebugFrame> frames, DebugFrame? selected)
    {
        if (selected is null) return """<p class="card">No stack frames were recorded.</p>""";
        var navigation = new StringBuilder();
        var sources = new StringBuilder();
        var excerpts = new Dictionary<(string?, int), string>();
        var hasHidden = frames.Any(f => !f.Application && !ReferenceEquals(f, selected));
        for (var index = 0; index < frames.Count; index++)
        {
            var frame = frames[index];
            var active = ReferenceEquals(frame, selected);
            var library = !active && !frame.Application;
            navigation.Append($$"""
                <button type="button" class="frame" data-library="{{(library ? "true" : "false")}}" aria-controls="source-{{index}}" aria-pressed="{{(active ? "true" : "false")}}" {{(library ? "hidden" : "")}}>
                <code>{{H(frame.Location)}}</code><span>{{H(frame.Method)}}</span></button>
                """);
            var key = (frame.SourcePath, frame.Line);
            if (!excerpts.TryGetValue(key, out var excerpt)) excerpts[key] = excerpt = frame.Excerpt(environment);
            sources.Append($$"""
                <div class="source" id="source-{{index}}" {{(active ? "" : "hidden")}}><div class="source-heading"><code>{{H(frame.Location)}}</code></div>
                {{excerpt}}</div>
                """);
        }
        var toggle = hasHidden ? """<button type="button" class="toggle" id="libraries" aria-expanded="false">Show library frames</button>""" : "";
        return $$"""
            <div class="trace"><div class="frame-list" role="group" aria-label="Stack frames">{{toggle}}{{navigation}}</div>
            <div class="source-panels" aria-live="polite">{{sources}}</div></div>
            """;
    }

    internal static string H(string value) => WebUtility.HtmlEncode(value);
    static string Row(string name, string value) => $"<dt>{H(name)}</dt><dd>{H(value)}</dd>";
    static string Asset(string name)
    {
        using var reader = new StreamReader(typeof(DeveloperExceptionPage).Assembly.GetManifestResourceStream("DotBlaze.DebugPage." + name)!);
        return reader.ReadToEnd();
    }
}
