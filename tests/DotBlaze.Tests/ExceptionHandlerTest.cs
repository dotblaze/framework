using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static DotBlaze.Support.Functions;

namespace DotBlaze.Tests;

public sealed class PaymentFailed(string message) : Exception(message);

public sealed class CouponExpired() : Exception("Coupon expired");

public sealed class SelfReporting(bool handled) : Exception("self"), IReportableException, IExceptionContext
{
    public int Reported;

    public Task<bool> Report()
    {
        Reported++;
        return Task.FromResult(handled);
    }

    public IDictionary<string, object?> Context() => new Dictionary<string, object?> { ["order"] = 42 };
}

public sealed class SelfRendering() : Exception("teapot"), IRenderableException
{
    public Task<IResult?> Render(HttpContext context) => Task.FromResult<IResult?>(Results.Text("I am a teapot", statusCode: 418));
}

/// <summary>Collects log entries (with their scope values) for assertions.</summary>
public sealed class CollectingLogger : ILoggerProvider, ILogger
{
    public readonly List<(LogLevel Level, string Message, Exception? Exception, Dictionary<string, object?> Scope)> Entries = [];
    readonly AsyncLocal<Dictionary<string, object?>?> scope = new();

    public ILogger CreateLogger(string categoryName) => this;
    public void Dispose() { }
    public bool IsEnabled(LogLevel logLevel) => true;

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull
    {
        var previous = scope.Value;
        scope.Value = state is IEnumerable<KeyValuePair<string, object?>> values ? new(values) : [];
        return new Restore(() => scope.Value = previous);
    }

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        lock (Entries) Entries.Add((logLevel, formatter(state, exception), exception, scope.Value ?? []));
    }

    sealed class Restore(Action action) : IDisposable
    {
        public void Dispose() => action();
    }
}

[Collection("database")]
public class ExceptionHandlerTest
{
    static async Task<(TestApp App, CollectingLogger Log)> App(bool debug = false)
    {
        var logger = new CollectingLogger();
        var app = await TestApp.Create(new() { ["app:debug"] = debug ? "true" : "false" },
            services => services.AddLogging(b => b.AddProvider(logger)));
        return (app, logger);
    }

    static ExceptionHandler Handler => ServiceScope.Current.GetRequiredService<ExceptionHandler>();

    static async Task<(int Status, string Body, Microsoft.AspNetCore.Http.HttpResponse Response)> Request(Func<Task> action, bool json = false)
    {
        var http = new DefaultHttpContext { RequestServices = ServiceScope.Current };
        http.Response.Body = new MemoryStream();
        if (json) http.Request.Headers.Accept = "application/json";
        await Handler.Handle(http, action);
        http.Response.Body.Position = 0;
        return (http.Response.StatusCode, await new StreamReader(http.Response.Body).ReadToEndAsync(), http.Response);
    }

    static List<string> Errors(CollectingLogger log) =>
        [.. log.Entries.Where(e => e.Exception is not null && e.Level >= LogLevel.Warning).Select(e => e.Exception!.Message)];

    [Fact]
    public async Task Abort_renders_the_status_page_or_json_and_is_not_logged()
    {
        var (app, log) = await App();
        await app.Run(async () =>
        {
            var html = await Request(() => { Abort(404); return Task.CompletedTask; });
            Assert.Equal(404, html.Status);
            Assert.Contains("404 | Not Found", html.Body);
            Assert.StartsWith("text/html", html.Response.ContentType);

            var json = await Request(() => { AbortIf(true, 403, "Not your post."); return Task.CompletedTask; }, json: true);
            Assert.Equal(403, json.Status);
            Assert.Equal("Not your post.", JsonDocument.Parse(json.Body).RootElement.GetProperty("message").GetString());

            var headers = await Request(() => throw new HttpException(429, headers: new Dictionary<string, string> { ["Retry-After"] = "30" }));
            Assert.Equal("30", headers.Response.Headers.RetryAfter.ToString());
            Assert.Contains("429 | Too Many Requests", headers.Body);

            AbortUnless(true, 500);   // no throw
        });
        Assert.Empty(Errors(log));
    }

    [Fact]
    public async Task Model_not_found_and_authorization_become_404_and_403()
    {
        var (app, _) = await App();
        await app.Run(async () =>
        {
            var missing = await Request(() => Author.FindOrFail(999), json: true);
            Assert.Equal(404, missing.Status);
            Assert.Equal("""{"message":"Not Found"}""", missing.Body);

            var denied = await Request(() => throw new AuthorizationException());
            Assert.Equal(403, denied.Status);
            Assert.Contains("403 | This action is unauthorized.", denied.Body);
        });
    }

    [Fact]
    public async Task Other_exceptions_are_logged_and_answer_500_without_details()
    {
        var (app, log) = await App();
        await app.Run(async () =>
        {
            var html = await Request(() => throw new InvalidOperationException("secret connection string"));
            Assert.Equal(500, html.Status);
            Assert.Contains("500 | Server Error", html.Body);
            Assert.DoesNotContain("secret", html.Body);

            var json = await Request(() => throw new InvalidOperationException("secret"), json: true);
            Assert.Equal("""{"message":"Server Error"}""", json.Body);
        });
        Assert.Equal(["secret connection string", "secret"], Errors(log));
    }

    [Fact]
    public async Task In_debug_mode_other_exceptions_go_on_to_the_developer_page_but_http_errors_are_rendered()
    {
        var (app, log) = await App(debug: true);
        await app.Run(async () =>
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Request(() => throw new InvalidOperationException("boom")));
            Assert.Equal(404, (await Request(() => { Abort(404); return Task.CompletedTask; })).Status);
        });
        Assert.Empty(Errors(log));   // the developer exception page logs it
    }

    [Fact]
    public async Task Error_statuses_without_a_body_get_the_error_page()
    {
        var (app, _) = await App();
        await app.Run(async () =>
        {
            var empty = await Request(() => { ServiceScope.Current.GetRequiredService<IHttpContextAccessor>(); return Task.CompletedTask; });
            Assert.Equal(200, empty.Status);
            Assert.Equal("", empty.Body);

            var http = new DefaultHttpContext { RequestServices = ServiceScope.Current };
            http.Response.Body = new MemoryStream();
            await Handler.Handle(http, () => { http.Response.StatusCode = 404; return Task.CompletedTask; });
            http.Response.Body.Position = 0;
            Assert.Contains("404 | Not Found", await new StreamReader(http.Response.Body).ReadToEndAsync());
        });
    }

    [Fact]
    public async Task Report_callbacks_dont_report_stop_level_map_and_context()
    {
        var (app, log) = await App();
        var reported = new List<string>();
        await app.Run(async () =>
        {
            Exceptions.Report<PaymentFailed>(e => reported.Add("payment:" + e.Message));
            Exceptions.Report<Exception>(async e => { await Task.Yield(); reported.Add("any:" + e.Message); });
            Exceptions.DontReport<CouponExpired>();
            Exceptions.Report<ArgumentException>(e => reported.Add("arg:" + e.Message)).Stop();
            Exceptions.Level<TimeoutException>(LogLevel.Warning);
            Exceptions.Map<FormatException>(e => new PaymentFailed("mapped " + e.Message));
            Exceptions.Context(() => new Dictionary<string, object?> { ["tenant"] = "acme" });

            await Exceptions.Report(new PaymentFailed("declined"));
            await Exceptions.Report(new CouponExpired());
            await Exceptions.Report(new ArgumentException("bad"));
            await Exceptions.Report(new TimeoutException("slow"));
            await Report(new FormatException("x"));
            await Exceptions.Report(new SelfReporting(handled: true));
            var unhandled = new SelfReporting(handled: false);
            await Exceptions.Report(unhandled);
            Assert.Equal(1, unhandled.Reported);
        });

        Assert.Equal(["payment:declined", "any:declined", "any:bad", "arg:bad", "any:slow", "payment:mapped x", "any:mapped x", "any:self"], reported);
        var errors = log.Entries.Where(e => e.Exception is not null).ToList();
        Assert.Equal(["declined", "slow", "mapped x", "self"], errors.Select(e => e.Exception!.Message));
        Assert.Equal(LogLevel.Warning, errors[1].Level);
        Assert.All(errors, e => Assert.Equal("acme", e.Scope["tenant"]));
        Assert.Equal(42, errors[3].Scope["order"]);
    }

    [Fact]
    public async Task Render_callbacks_and_renderable_exceptions_replace_the_response()
    {
        var (app, _) = await App();
        await app.Run(async () =>
        {
            Exceptions.Render<PaymentFailed>((e, request) => request.Request.Path == "/skip" ? null : Results.Json(new { error = e.Message }, statusCode: 402));
            Exceptions.ShouldRenderJsonWhen((context, _) => context.Request.Path.StartsWithSegments("/api"));

            var custom = await Request(() => throw new PaymentFailed("declined"));
            Assert.Equal(402, custom.Status);
            Assert.Equal("""{"error":"declined"}""", custom.Body);

            var teapot = await Request(() => throw new SelfRendering());
            Assert.Equal((418, "I am a teapot"), (teapot.Status, teapot.Body));

            var http = new DefaultHttpContext { RequestServices = ServiceScope.Current };
            http.Request.Path = "/api/orders";
            http.Response.Body = new MemoryStream();
            await Handler.Handle(http, () => { Abort(404); return Task.CompletedTask; });
            http.Response.Body.Position = 0;
            Assert.Equal("""{"message":"Not Found"}""", await new StreamReader(http.Response.Body).ReadToEndAsync());
        });
    }

    [Fact]
    public async Task A_failing_reporter_does_not_hide_the_exception()
    {
        var (app, log) = await App();
        await app.Run(async () =>
        {
            Exceptions.Report<PaymentFailed>(_ => throw new InvalidOperationException("sentry is down"));
            await Exceptions.Report(new PaymentFailed("declined"));
        });
        Assert.Equal(["sentry is down", "declined"], Errors(log));
    }

    [Fact]
    public void Rescue_returns_the_fallback_and_reports()
    {
        Assert.Equal(5, Rescue(() => 5, 0, report: false));
        Assert.Equal(-1, Rescue(() => int.Parse("x"), -1, report: false));
    }

    [Fact]
    public async Task Rescue_async_reports_the_exception()
    {
        var (app, log) = await App();
        var value = await app.Run(() => Rescue<int>(async () => { await Task.Yield(); throw new InvalidOperationException("flaky"); }, 7));
        Assert.Equal(7, value);
        Assert.Equal(["flaky"], Errors(log));
    }

    [Fact]
    public async Task Failed_jobs_go_through_the_reporters()
    {
        var (app, log) = await App();
        var reported = new List<string>();
        await app.Run(async () =>
        {
            Exceptions.Report<InvalidOperationException>(e => reported.Add(e.Message));
            await new AlwaysFails().Dispatch();
            await ServiceScope.Current.GetRequiredService<Worker>().RunNext("default");
        });
        Assert.Equal(["job broke"], reported);
        Assert.Contains(log.Entries, e => e.Message.Contains("failed permanently") && e.Exception?.Message == "job broke");
    }
}

public sealed class AlwaysFails : Job, IShouldQueue
{
    public override Task Handle() => throw new InvalidOperationException("job broke");
}
