# Approval workflows

Model a two-person approval with a draft owner and an independent reviewer. Use the allowed transitions to build buttons and validate the same rules when submitting.

[DotBlaze.Workflow](../src/DotBlaze.Workflow) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [API reference](#api)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

This package is a [local preview](package-directory.md#local-previews). Use a feed containing matching builds. Target .NET 10 and the DotBlaze 1.5.x line used in this checkout. In an application that does not yet reference this package, run the following from its project directory.

```shell
dotnet add package DotBlaze.Workflow
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Workflow/DotBlaze.Workflow.csproj
```

Apply the migration for `workflow_items` and `workflow_history`. Choose one subject per process instance within the tenant. Resolve actor identities from an authenticated request.

For a new host, review the [migration setup](migrations.md) and run `dotblaze migrate` (SDK fallback `dotnet run -- migrate`) against a development database. The test host prepares its own schema.

<a name="usage"></a>

## Integration steps

1. Start at draft revision 1. Define a distinct action for each source stage. In a host, query current permissions inside each predicate.
2. Use `Available` to display actions. Send the subject, observed revision, action and reason to `Move`. The service reloads and checks eligibility inside its transaction.
3. Use a nonblank reason of at most 1,000 characters. The optional notification runs after commit. Use an outbox if an external effect must survive a worker restart.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/WorkflowGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Workflow;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class WorkflowGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        var flow = new DotBlaze.Workflow.Process("team-4", [
            new("draft", "submit", "review", (item, actor) => Task.FromResult(item.Applicant == actor)),
            new("review", "approve", "approved", (item, actor) =>
                Task.FromResult(actor == "reviewer" && actor != item.Applicant))
        ]);
        await flow.Start("order-4", "author");
        await flow.Move("order-4", 1, "author", "submit", "Ready");
        var review = (await flow.Find("order-4"))!;
        Assert.Empty(await flow.Available(review, "author"));
        await Assert.ThrowsAsync<AuthorizationException>(() =>
            flow.Move("order-4", 2, "author", "approve", "Self"));
        await flow.Move("order-4", 2, "reviewer", "approve", "Checked");
        Assert.Equal(3L, (await flow.Find("order-4"))!.Revision);
        await Assert.ThrowsAsync<StaleDecision>(() =>
            flow.Move("order-4", 2, "reviewer", "approve", "Late"));
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~WorkflowGuideTest
```

The author submits the draft but cannot approve it. Approval advances to revision 3. A second decision based on revision 2 fails. The linked race test also verifies exactly one winning history row.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Workflow`. The linked declarations include implementation details and any additional members.

<a name="api-transition"></a>

### [`Transition`](../src/DotBlaze.Workflow/Workflow.cs)

```text
Transition(string From, string Action, string To, Func<WorkItem, string, Task<bool>> Allowed)
```

<a name="api-staledecision"></a>

### [`StaleDecision`](../src/DotBlaze.Workflow/Workflow.cs)

```text
StaleDecision()
```

<a name="api-process"></a>

### [`Process`](../src/DotBlaze.Workflow/Workflow.cs)

```text
Process(string tenant, IReadOnlyList<Transition> rules, Func<WorkItem, Task>? notify = null)
Task<WorkItem?> Find(string subject)
Task Start(string subject, string applicant)
Task<List<Transition>> Available(WorkItem item, string actor)
Task Move(string subject, long revision, string actor, string action, string reason)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **StaleDecision.** Reload the item and available actions. Show the winning decision before accepting another attempt.
- **No actions.** Compare the persisted stage and the predicate for the current actor. An empty list can be the intended terminal state.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/OperationsTest.Acceptance.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~OperationsTest.Concurrent_decisions
```

[Document revisions and approval](document.md) · [Event triggers and retryable actions](automation.md)
