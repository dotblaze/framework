using FluentValidation;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DotBlaze.Tests;

public class FacadeFeaturesTest
{
    [Fact]
    public async Task Clocks_nest_restore_and_are_isolated_between_async_flows()
    {
        var instant = DateTimeOffset.Parse("2030-01-02T03:04:05Z");
        using (var clock = Date.Freeze(instant))
        {
            clock.Advance(TimeSpan.FromMinutes(2));
            Assert.Equal(instant.AddMinutes(2), Date.UtcNow);
            using (Date.Freeze(instant.AddDays(1))) Assert.Equal(instant.AddDays(1), Date.UtcNow);
            Assert.Equal(instant.AddMinutes(2), Date.UtcNow);
            var other = await Task.Run(async () =>
            {
                using var nested = Date.Freeze(instant.AddYears(1));
                await Task.Yield();
                return Date.UtcNow;
            });
            Assert.Equal(instant.AddYears(1), other);
            Assert.Equal(instant.AddMinutes(2), Date.UtcNow);
            Assert.Throws<ArgumentOutOfRangeException>(() => clock.Advance(TimeSpan.FromSeconds(-1)));
        }
        Assert.InRange(Date.UtcNow, DateTimeOffset.UtcNow.AddSeconds(-2), DateTimeOffset.UtcNow.AddSeconds(2));
    }

    sealed record Input(string Email);

    [Fact]
    public async Task Standalone_validation_runs_async_rules_and_preserves_errors()
    {
        static void Rules(RuleSet<Input> rules)
        {
            rules.Field(x => x.Email).NotEmpty().EmailAddress();
            rules.Field(x => x.Email).MustAsync(async (value, _) => { await Task.Yield(); return value != "used@test.com"; })
                .WithMessage("Already used");
        }
        Assert.True((await Validator.Validate(new Input("new@test.com"), Rules)).IsValid);
        var result = await Validator.Validate(new Input("used@test.com"), Rules);
        Assert.Equal("Already used", Assert.Single(result.Errors).ErrorMessage);
        await Assert.ThrowsAsync<ValidationException>(() => Validator.ValidateOrThrow(new Input(""), Rules));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Validator.Validate(new Input("x@test.com"), Rules, cancelled.Token));
    }

    [Fact]
    public async Task Pipeline_preserves_order_supports_short_circuit_and_DI()
    {
        var events = new List<string>();
        var result = await Pipeline.Send(3).Through(
            async (value, next) => { events.Add("before"); var n = await next(value + 1); events.Add("after"); return n + 1; },
            (value, next) => { events.Add("inner"); return next(value * 2); }).ThenReturn();
        Assert.Equal(9, result);
        Assert.Equal(["before", "inner", "after"], events);
        Assert.Equal(7, await Pipeline.Send(1).Through((value, _) => Task.FromResult(7))
            .Then(_ => throw new InvalidOperationException("unreachable")));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Pipeline.Send(1).Through((value, next) => next(value)).Then(_ => throw new InvalidOperationException("propagate")));
        using var services = new ServiceCollection().AddSingleton(new Increment(5)).BuildServiceProvider();
        await ServiceScope.Run(services, async () =>
            Assert.Equal(8, await Pipeline.Send(3).Through<AddPipe>().ThenReturn()));
    }

    public sealed record Increment(int By);
    public sealed class AddPipe(Increment increment) : IPipe<int>
    {
        public Task<int> Handle(int value, Func<int, Task<int>> next) => next(value + increment.By);
    }

    [Fact]
    public async Task Context_is_serialized_at_add_and_available_in_platform_logging_scopes()
    {
        var provider = new ScopeLogger();
        using var services = new ServiceCollection().AddScoped<ContextRepository>()
            .AddLogging(b => b.AddProvider(provider)).BuildServiceProvider();
        await Task.WhenAll(new[] { "one", "two" }.Select(id => ServiceScope.Run(services, async () =>
        {
            var data = new Dictionary<string, string> { ["id"] = id };
            Context.Add("request", data);
            data["id"] = "modified";
            await Task.Yield();
            var logger = ServiceScope.Current.GetRequiredService<ILogger<FacadeFeaturesTest>>();
            logger.LogInformation("Recorded");
            Assert.Equal(id, Context.Get<Dictionary<string, string>>("request")!["id"]);
            Context.Forget("request");
            Assert.False(Context.Has("request"));
        })));
        Assert.Equal(["one", "two"], provider.Ids.Order());
        Assert.All(provider.Text, text => Assert.Contains("\"request\":", text));
    }

    sealed class ScopeLogger : ILoggerProvider, ISupportExternalScope
    {
        IExternalScopeProvider scopes = new LoggerExternalScopeProvider();
        public System.Collections.Concurrent.ConcurrentBag<string> Ids { get; } = [];
        public System.Collections.Concurrent.ConcurrentBag<string> Text { get; } = [];
        public void SetScopeProvider(IExternalScopeProvider provider) => scopes = provider;
        public ILogger CreateLogger(string categoryName) => new Logger(this);
        public void Dispose() { }
        sealed class Logger(ScopeLogger owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => owner.scopes.Push(state);
            public bool IsEnabled(LogLevel level) => true;
            public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> formatter) =>
                owner.scopes.ForEachScope((scope, _) =>
                {
                    if (scope is not IEnumerable<KeyValuePair<string, object?>> values) return;
                    owner.Text.Add(scope.ToString()!);
                    foreach (var pair in values.Where(p => p.Key == "request"))
                        owner.Ids.Add(((System.Text.Json.JsonElement)pair.Value!).GetProperty("id").GetString()!);
                }, 0);
        }
    }

    [Fact]
    public async Task Logging_context_survives_disposal_of_the_originating_service_scope()
    {
        using var services = new ServiceCollection().AddScoped<ContextRepository>().BuildServiceProvider();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? detached = null;
        ContextLogScope? captured = null;
        await ServiceScope.Run(services, () =>
        {
            Context.Add("request_id", "completed-request");
            captured = new ContextLogScope(Context.Bound);
            detached = Task.Run(async () =>
            {
                await release.Task;
                Assert.Equal("completed-request", Context.All()["request_id"].GetString());
                Assert.Contains("completed-request", captured.ToString());
                Assert.Single(captured);
            });
            return Task.CompletedTask;
        });
        release.SetResult();
        await detached!;
        Assert.Contains("completed-request", captured!.ToString());
        Assert.Empty(Context.All());
    }
}

[Collection("database")]
public class FacadeIntegrationTest
{
    [Fact]
    public async Task Concurrent_sync_jobs_have_their_own_context_and_preserve_the_caller()
    {
        var app = await TestApp.Create(new() { ["queue:default"] = "sync" },
            services => services.AddSingleton<ContextJobBarrier>());
        await app.Run(async () =>
        {
            Context.Add("request_id", "caller");
            async Task Dispatch(string value) => await new ConcurrentContextJob { Value = value }.Dispatch();
            await Task.WhenAll(Dispatch("one"), Dispatch("two"));
            Assert.Equal("caller", Context.Get<string>("request_id"));
        });
    }

    [Fact]
    public async Task Redispatching_a_job_captures_new_context_even_after_commit()
    {
        var app = await TestApp.Create();
        var key = Guid.NewGuid().ToString();
        await app.Run(async () =>
        {
            var job = new ContextProbeJob { Key = key };
            await DB.Transaction(async () =>
            {
                Context.Add("request_id", "one");
                await job.Dispatch().AfterCommit();
                Context.Add("request_id", "two");
                await job.Dispatch().AfterCommit();
                Context.Flush();
            });
        });
        while (await app.Services.GetRequiredService<Worker>().RunNext("default")) { }
        Assert.Equal(["one", "two"], Probe.Of(key));
    }

    [Fact]
    public async Task Frozen_clock_controls_model_timestamps_cache_rate_limits_signed_urls_and_delayed_jobs()
    {
        var app = await TestApp.Create();
        using var clock = Date.Freeze(DateTimeOffset.Parse("2030-01-02T03:04:05Z"));
        var key = Guid.NewGuid().ToString();
        var request = new DefaultHttpContext().Request;
        await app.Run(async () =>
        {
            var author = await Author.Create(new { Name = "Clock", Password = "x" });
            Assert.Equal(Date.UtcNow.UtcDateTime, author.CreatedAt);
            await Cache.Put("clock", "value", TimeSpan.FromSeconds(10));
            await RateLimiter.Hit("clock", 10);
            Route.Get<UrlTest.LinkController>("/clock", c => c.Show).Name("clock.test");
            var signed = new Uri(URL.SignedRoute("clock.test", expires: TimeSpan.FromSeconds(10)));
            request.Path = signed.AbsolutePath;
            request.QueryString = new QueryString(signed.Query);
            Assert.True(URL.HasValidSignature(request));
            await new ContextProbeJob { Key = key }.Dispatch().Delay(TimeSpan.FromSeconds(10));
            Assert.True(await Cache.Has("clock"));
            Assert.True(await RateLimiter.TooManyAttempts("clock", 1));
        });
        Assert.False(await app.Services.GetRequiredService<Worker>().RunNext("default"));
        clock.Advance(TimeSpan.FromSeconds(11));
        await app.Run(async () =>
        {
            Assert.False(await Cache.Has("clock"));
            Assert.False(await RateLimiter.TooManyAttempts("clock", 1));
            Assert.False(URL.HasValidSignature(request));
        });
        Assert.True(await app.Services.GetRequiredService<Worker>().RunNext("default"));
        Assert.Single(Probe.Of(key));
    }

    [Theory]
    [InlineData("database")]
    [InlineData("sync")]
    public async Task Context_travels_with_jobs_and_does_not_leak_into_the_next_job(string driver)
    {
        var app = await TestApp.Create(new() { ["queue:default"] = driver });
        var key = Guid.NewGuid().ToString();
        await app.Run(async () =>
        {
            Context.Add("request_id", "request-one");
            var log = Log.Fake();
            Log.Info("dispatching");
            Assert.Equal("request-one", Assert.Single(log.Entries).Context["request_id"].GetString());
            await new ContextProbeJob { Key = key }.Dispatch();
            Assert.Equal("request-one", Context.Get<string>("request_id"));
            Context.Flush();
            await new ContextProbeJob { Key = key }.Dispatch();
            Assert.False(Context.Has("request_id"));
        });
        if (driver == "database")
            while (await app.Services.GetRequiredService<Worker>().RunNext("default")) { }
        Assert.Equal(["request-one", "none"], Probe.Of(key));
        await app.Run(() => { Assert.Empty(Context.All()); return Task.CompletedTask; });
    }

    [Fact]
    public async Task Artisan_reuses_commands_and_isolates_nested_context()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            Context.Add("request_id", "caller");
            using var output = new StringWriter();
            Assert.Equal(0, await Artisan.Call("greet \"Ada Lovelace\" --shout", output));
            Assert.Contains("HELLO ADA LOVELACE", output.ToString());
            Assert.Equal(0, await Artisan.Call("context:probe", output));
            Assert.Equal("caller", Context.Get<string>("request_id"));
            Assert.Contains("caller", output.ToString());
            using var error = new StringWriter();
            Assert.Equal(1, await Artisan.Call("missing-command", error: error));
            Assert.Contains("Unknown command", error.ToString());
            Assert.Throws<ArgumentException>(() => { _ = Artisan.Call(""); });
        });
    }
}

public sealed class ContextProbeJob : Job, IShouldQueue
{
    public string Key { get; set; } = "";
    public override Task Handle()
    {
        Probe.Record(Key, Context.Get("request_id", "none")!);
        Context.Add("request_id", "changed-in-job");
        return Task.CompletedTask;
    }
}

public sealed class ContextProbeCommand : Command
{
    public override string Signature => "context:probe";
    public override Task<int> Handle()
    {
        Line(Context.Get("request_id", "none")!);
        Context.Add("request_id", "changed-in-command");
        return Task.FromResult(0);
    }
}

public sealed class ContextJobBarrier
{
    int arrivals;
    readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task Wait()
    {
        if (Interlocked.Increment(ref arrivals) == 2) ready.SetResult();
        return ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }
}

public sealed class ConcurrentContextJob : Job, IShouldQueue
{
    public string Value { get; set; } = "";
    public override async Task Handle()
    {
        Context.Add("request_id", Value);
        await Service<ContextJobBarrier>().Wait();
        Assert.Equal(Value, Context.Get<string>("request_id"));
        await ServiceScope.Run(ServiceScope.Current, () =>
        {
            Assert.Empty(Context.All());
            return Task.CompletedTask;
        });
        Assert.Equal(Value, Context.Get<string>("request_id"));
    }
}
