# Liveness and readiness checks

Keep a running process distinguishable from a service ready to accept traffic. Simulate a database failure without disabling a real dependency.

[DotBlaze.Health](../src/DotBlaze.Health) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [API reference](#api)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

Target .NET 10 and the DotBlaze 1.5.x line used in this checkout. In an application that does not yet reference this package, run the following from its project directory.

```shell
dotnet add package DotBlaze.Health
```

Register `DotBlaze.Health.HealthChecks.Map(details: () => Gate.Allows("health.details")).Database().CacheStore()` once during boot as shown in [AppServiceProvider](../samples/SampleApp/app/Providers/AppServiceProvider.cs). Define the details ability before granting it.

<a name="usage"></a>

## Integration steps

1. Use `/health/live` for process probes. A missing dependency should influence traffic routing instead of triggering repeated process restarts.
2. Add a named check with a timeout and pass its cancellation token through to I/O. Use `required: false` for dependencies that can degrade independently.
3. Route traffic according to `/health/ready`. Keep diagnostic details behind your gate. The second host isolates the failing check from the healthy one.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/HealthGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) runs the SampleApp host. Leave its providers and routes enabled.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Health;
using System.Net;
using Microsoft.Extensions.DependencyInjection;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class HealthGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Exercise()
    {
        var client = app.Browser();
        Assert.Contains("live", await client.GetStringAsync("/health/live"));
        Assert.Contains("ready", await client.GetStringAsync("/health/ready"));
        using var unavailable = new BlogApp();
        unavailable.Services.GetRequiredService<HealthChecks>().Add("private-db-service",
            _ => throw new InvalidOperationException("secret detail"));
        var failure = await unavailable.Browser().GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failure.StatusCode);
        Assert.DoesNotContain("private-db-service", await failure.Content.ReadAsStringAsync());
        Assert.DoesNotContain("secret detail", await failure.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await unavailable.Browser().GetAsync("/health/live")).StatusCode);
    }
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~HealthGuideTest
```

The healthy endpoints return live and ready. The failing required check produces HTTP 503 without exposing the dependency name or exception message. Liveness remains HTTP 200.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Health`. The linked declarations include implementation details and any additional members.

<a name="api-healthchecks"></a>

### [`HealthChecks`](../src/DotBlaze.Health/Health.cs)

```text
HealthChecks Add(string name, Func<CancellationToken, Task<bool>> check, TimeSpan? timeout = null, bool required = true)
HealthChecks Database()
HealthChecks CacheStore()
HealthChecks Map(string prefix = "/health", Func<Task<bool>>? details = null)
Task<(bool Ready, Dictionary<string, bool> Results)> Run(CancellationToken token = default)
```

<a name="api-healthcontroller"></a>

### [`HealthController`](../src/DotBlaze.Health/Health.cs)

```text
HealthController(HealthChecks checks)
IActionResult Liveness()
Task<IActionResult> Readiness()
Task<IActionResult> Details()
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Always unready.** Check the registered database and cache separately in a trusted context. Confirm connection settings and probe deadlines.
- **Details denied.** Check the gate and logged-in identity. Keep public load balancers on the readiness endpoint.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/WorkspaceTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~WorkspaceTest.Health_routes
```

[Deployment](deployment.md) · [Cache](cache.md) · [Database](database.md)
