using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.Health;

public sealed class HealthProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config) => services.AddSingleton<HealthChecks>();
}

public sealed class HealthChecks
{
    sealed record Probe(string Name, Func<CancellationToken, Task<bool>> Test, TimeSpan Timeout, bool Required);
    readonly List<Probe> checks = [];
    internal Func<Task<bool>>? Authorized;

    public HealthChecks Add(string name, Func<CancellationToken, Task<bool>> check, TimeSpan? timeout = null, bool required = true)
    {
        var limit = timeout ?? TimeSpan.FromSeconds(2);
        if (string.IsNullOrWhiteSpace(name) || checks.Any(c => c.Name == name) || limit <= TimeSpan.Zero)
            throw new ArgumentException("Supply a unique check name and positive timeout.");
        checks.Add(new(name, check, limit, required));
        return this;
    }

    public HealthChecks Database() => Add("database", token => DB.Connection().Context.Database.CanConnectAsync(token));

    public HealthChecks CacheStore() => Add("cache", async token =>
    {
        var key = "health:" + Guid.NewGuid().ToString("N");
        await Cache.Put(key, true, TimeSpan.FromSeconds(30));
        try { return await Cache.Get<bool>(key); }
        finally { await Cache.Forget(key); }
    });

    public static HealthChecks Map(string prefix = "/health", Func<Task<bool>>? details = null)
    {
        var registry = Facade.Resolve<HealthChecks>();
        registry.Authorized = details;
        Route.Get<HealthController>(prefix + "/live", c => c.Liveness);
        Route.Get<HealthController>(prefix + "/ready", c => c.Readiness);
        if (details != null) Route.Get<HealthController>(prefix + "/details", c => c.Details).Middleware("auth");
        return registry;
    }

    public async Task<(bool Ready, Dictionary<string, bool> Results)> Run(CancellationToken token = default)
    {
        var root = ServiceScope.Current;
        async Task<bool> Evaluate(Probe probe)
        {
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
            cancel.CancelAfter(probe.Timeout);
            var cancellation = cancel.Token;
            var passed = false;
            try
            {
                await Task.Run(() => ServiceScope.Run(root, async () => passed = await probe.Test(cancellation)), cancellation)
                    .WaitAsync(cancellation);
                return passed;
            }
            catch (Exception) when (!token.IsCancellationRequested) { return false; }
        }
        var results = await Task.WhenAll(checks.Select(Evaluate));
        return (checks.Select((c, i) => !c.Required || results[i]).All(x => x), checks.Select((c, i) => (c.Name, results[i])).ToDictionary());
    }
}

public sealed class HealthController(HealthChecks checks) : BaseController
{
    public IActionResult Liveness() => Ok(new { status = "live" });
    public async Task<IActionResult> Readiness()
    {
        Response.Headers.CacheControl = "no-store";
        var (ready, _) = await checks.Run(HttpContext.RequestAborted);
        return StatusCode(ready ? 200 : 503, new { status = ready ? "ready" : "unavailable" });
    }
    public async Task<IActionResult> Details()
    {
        if (checks.Authorized is null || !await checks.Authorized()) throw new AuthorizationException();
        Response.Headers.CacheControl = "no-store";
        var (ready, results) = await checks.Run(HttpContext.RequestAborted);
        return StatusCode(ready ? 200 : 503, new { ready, checks = results });
    }
}
