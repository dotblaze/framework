# Event triggers and retryable actions

Run ordered actions after an approval and retry only unfinished work. Keep an attempt history without recording raw event data.

[DotBlaze.Automation](../src/DotBlaze.Automation) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [Preview and publish decision rules](#integration)
- [API reference](#api)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

Target .NET 10 and use the same DotBlaze 1.5.x version for all first-party packages. In an application that does not yet reference this package, run the following from its project directory.

```shell
dotnet add package DotBlaze.Automation
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Automation/DotBlaze.Automation.csproj
```

Direct project dependencies include [DotBlaze.Settings](../src/DotBlaze.Settings). Keep their versions aligned with the host.

Apply automation migrations and register typed triggers during application setup. Use a stable recipe scope and unique step names. Persist a durable event identifier with the business event.

For a new host, review the [migration setup](migrations.md) and run `dotblaze migrate` (SDK fallback `dotnet run -- migrate`) against a development database. The test host prepares its own schema.

<a name="usage"></a>

## Integration steps

1. Register `approved` once for the chosen input type. Use the same event ID when retrying. A fresh ID represents new work.
2. Keep each successful write on the same connection as its step marker. Enqueue external work transactionally. The in-memory counter below is a test probe only.
3. Inspect `History` after a failure. Retry with the same event ID. Use `Builder<T>.Simulate` with pure conditions before publishing named steps. Review [the editor](../src/DotBlaze.Automation/editor.js) for the browser integration.

A single call chain can contain up to eight active recipes. Each must use a different scope, even when nested recipes use different input types. Re-entering an active scope or starting a ninth recipe raises `InvalidOperationException`.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/AutomationGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Automation;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class AutomationGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        var calls = 0;
        var fail = true;
        var recipe = new Recipe<int>("retry", new Step<int>("notify", _ => true, _ => { calls++; return Task.CompletedTask; }),
            new Step<int>("index", _ => true, _ => fail ? throw new IOException("private") : Task.CompletedTask));
        var triggers = new Triggers<int>();
        triggers.Register("approved", (id, input) => recipe.Run(id, input));
        await Assert.ThrowsAsync<IOException>(() => triggers.Fire("approved", "event", 1));
        fail = false;
        Assert.Equal(["index"], await triggers.Fire("approved", "event", 1));
        Assert.Equal(1, calls);
        Assert.Equal(["completed", "failed", "completed"], (await recipe.History("event")).Select(a => a.Outcome));
        Recipe<int>? cycle = null;
        cycle = new("cycle", new Step<int>("again", _ => true, input => cycle!.Run("event", input)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => cycle.Run("event", 1));
        Assert.Equal("failed", Assert.Single(await cycle.History("event")).Outcome);
        fail = true;
        await Assert.ThrowsAsync<IOException>(() => DB.Transaction(() => recipe.Run("outer", 2)));
        Assert.Equal("failed", Assert.Single(await recipe.History("outer")).Outcome);
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~AutomationGuideTest
```

The notify step executes once. The index step fails, then completes on retry. The recursive recipe is rejected and the failed attempt remains visible after rollback.

<a name="integration"></a>

## Preview and publish decision rules

The [SampleApp routes](../samples/SampleApp/routes/web.cs) are available in Development and Testing. Sign in as a verified team member. Prefix each path below with `/_tools/{teamId}` for that team. Follow the [client module](../samples/SampleApp/wwwroot/js/team-tools.js) to send the session cookie and `RequestVerificationToken` on writes. The [controller](../samples/SampleApp/app/Http/Controllers/ToolsController.cs) checks access on each request.

As the team administrator, read `GET /schema` and retain `rules.revision`. The [decision catalog](../samples/SampleApp/app/Http/Controllers/Api/DocumentsController.cs) maps `notify` to approved items, `return` to returned items and `reject` to rejected items. Preview the following selection with `POST /rules`.

```json
{ "steps": ["notify", "return"], "revision": 0, "simulate": "returned" }
```

Expect `["return"]` with no notification sent. Preview evaluates conditions without publishing. To publish, omit `simulate` and supply the actual rules revision. For a first publication at revision zero the body is as follows.

```json
{ "steps": ["notify", "return"], "revision": 0 }
```

The builder accepts 1 to 32 distinct catalog entries. Repeated or unknown names produce HTTP 422 here. If another administrator changed the selection, HTTP 409 means the editor must read `rules` again and reconcile the order. When the business event fires, resolve the catalog again under the active team and use the persisted event ID for every retry.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Automation`. The linked declarations include implementation details and any additional members.

<a name="api-triggers-t"></a>

### [`Triggers<T>`](../src/DotBlaze.Automation/Automation.cs)

```text
Task<List<string>> Fire(string trigger, string eventId, T input)
```

<a name="api-step-t"></a>

### [`Step<T>`](../src/DotBlaze.Automation/Automation.cs)

```text
Step<T>(string Name, Func<T, bool> When, Func<T, Task> Execute)
```

<a name="api-recipe-t"></a>

### [`Recipe<T>`](../src/DotBlaze.Automation/Automation.cs)

```text
Recipe<T>(string scope, params Step<T>[] steps)
Task<List<Attempt>> History(string eventId)
Task<List<string>> Run(string eventId, T value, bool simulate = false)
```

<a name="api-builder-t"></a>

### [`Builder<T>`](../src/DotBlaze.Automation/Builder.cs)

```text
Builder<T>(string scope, string name, IReadOnlyDictionary<string, Step<T>> catalog, Func<Task<bool>> canPublish)
Task<SettingValue<string[]>> Read()
Task Publish(string[] names, long revision)
Task<List<string>> Simulate(string[] names, T input)
Task<List<string>> Run(string eventId, T input)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Duplicate work.** Compare the scope, event ID and step names across attempts. Keep side effects idempotent outside the database.
- **No simulated effect.** Simulation returns eligible names. It deliberately skips the action callbacks. Check conditions and preview input.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/OperationsTest.Acceptance.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~OperationsTest.Retry_keeps
```

[Approval workflows](workflow.md) · [Webhook outbox and retries](webhooks.md)
