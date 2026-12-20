# Transactional activity history

Record field changes alongside the business write and verify that a rolled-back edit leaves no audit row.

[DotBlaze.ActivityLog](../src/DotBlaze.ActivityLog) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.ActivityLog
```

Apply the activity migration. Derive scope, actor and correlation ID from the request. Choose stable subject types and keys for later history queries.

For a new host, review the [migration setup](migrations.md) and run `dotblaze migrate` (SDK fallback `dotnet run -- migrate`) against a development database. The test host prepares its own schema.

<a name="usage"></a>

## Integration steps

1. Create a small dictionary of `Change` pairs with the previous and new display values. Explicitly allowlist fields before logging.
2. Call `Record` inside the transaction that updates the model. To observe model events automatically, register `Activity.Observe<T>` once during boot and specify allowed scalar fields.
3. Authorize history reads before calling `History`. Filter using the exact scope, type and key. Preview retention decisions with `activity:prune` before enabling deletion.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/ActivityLogGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.ActivityLog;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class ActivityLogGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        var log = new Activity("test", "system");
        Task Record() => log.Record("item", "1", "changed", new Dictionary<string, Change>
        {
            ["Title"] = new("before", "after"), ["Password"] = new(null, "secret"),
            ["remember_token"] = new(null, "secret"), ["TwoFactorRecoveryCodes"] = new(null, "secret")
        });
        await Assert.ThrowsAsync<InvalidOperationException>(Record);
        await Assert.ThrowsAsync<ArgumentException>(() => DB.Transaction(async () =>
        {
            await Record();
            throw new ArgumentException();
        }));
        Assert.Empty(await Activity.History("test", "item", "1"));
        await DB.Transaction(Record);
        var entry = Assert.Single(await Activity.History("test", "item", "1"));
        Assert.DoesNotContain("secret", entry.ChangesJson);
        Assert.Equal("after", Assert.Single(entry.Changes).Value.After);
        Assert.Empty(await Activity.History("other", "item", "1"));
        var output = new StringWriter();
        Assert.Equal(0, await Artisan.Call("activity:prune test 2099-01-01", output));
        Assert.Contains("Matching entries: 1", output.ToString());
        Assert.Single(await Activity.History("test", "item", "1"));
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~ActivityLogGuideTest
```

The first write outside a transaction fails. A forced rollback produces zero entries. The committed row retains only the title change. The prune preview reports one match and leaves the row intact.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.ActivityLog`. The linked declarations include implementation details and any additional members.

<a name="api-change"></a>

### [`Change`](../src/DotBlaze.ActivityLog/Activity.cs)

```text
Change(string? Before, string? After)
```

<a name="api-activity"></a>

### [`Activity`](../src/DotBlaze.ActivityLog/Activity.cs)

```text
Activity(string scope, string actor, string? correlationId = null)
Task Record(string type, string key, string action, IReadOnlyDictionary<string, Change> changes)
Task<List<Entry>> History(string scope, string type, string key, int page = 1, int size = 20, string actorFilter = "", string actionFilter = "", bool lookAhead = false)
void Observe<T>(string type, Func<T, string> key, Func<T, Activity> resolve, params string[] fields)
```

<a name="api-pruneactivity"></a>

### [`PruneActivity`](../src/DotBlaze.ActivityLog/Activity.cs)

```text
Task<int> Handle()
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Missing event.** Check transaction boundaries, scope, actor filters and observer registration. A rollback intentionally removes its entry.
- **Sensitive values appear.** Built-in exclusions cover common credentials only. Never put secrets in labels, keys, correlation IDs or unrestricted free text.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/EditorialTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~EditorialTest.Audit_requires
```

[Record activity timelines](panel-activity-log.md) · [Scoped roles and permissions](permission.md)
