# Operations dashboard and report jobs

Let an editorial team save a report and collect a queued export. Check what happens when access changes between scheduling and delivery.

[DotBlaze.Panel.Operations](../src/DotBlaze.Panel.Operations) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [API reference](#api)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

Target .NET 10 and use the same DotBlaze 1.5.x version for all first-party packages. In an application that does not yet reference this package, run the following from its project directory.

```shell
dotnet add package DotBlaze.Panel.Operations
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Panel.Operations/DotBlaze.Panel.Operations.csproj
```

Direct project dependencies include [DotBlaze.Panel](../src/DotBlaze.Panel), [DotBlaze.Report](../src/DotBlaze.Report), [DotBlaze.Document](../src/DotBlaze.Document), [DotBlaze.Settings](../src/DotBlaze.Settings), [DotBlaze.Webhook](../src/DotBlaze.Webhook). Keep their versions aligned with the host.

Follow the [editorial setup](operations.md#run-the-editorial-example) for the panel provider, team data, database queue and database cache. Use a worker with the same application configuration. The fixture seeds a private team and advances the worker explicitly.

<a name="usage"></a>

## Integration steps

1. Resolve the panel and active team for each action. Save the report definition before calling `ReportJob.ScheduleSaved` with the panel, tenant key and actor.
2. Queue an immediate report and keep the ticket scoped to its owner. The worker must establish panel context and reauthorize before writing a result.
3. Collect through the component. Exercise cancellation, expiry and removal of the actor. The direct cache and membership writes below simulate those events in an isolated test database.

**PDF (Latin-1)** uses the built-in text renderer. To enable **PDF (Unicode)**, install Node, Playwright, Chromium and fonts for the languages you export. Set `operations__report_pdf_directory` on the application and each worker to an absolute, trusted directory containing Playwright. Optionally set `operations__report_pdf_font` to an installed font family. The default is `sans-serif`. The saved selection stores only the format `pdf-unicode`. Each host resolves its own renderer settings.

Select the format in step 3 and click **Save report** to use it for the next scheduled run. For the [download test](../tests/SampleApp.Tests/ReportExportTest.cs), set `DBZ_PLAYWRIGHT_DIR` as described in the [PDF setup](pdf.md#setup). The test checks the preview and reads the direct, queued and scheduled PDFs.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/PanelOperationsGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [QueuedBlogApp fixture](../tests/SampleApp.Tests/AuthFeaturesTest.cs) runs the SampleApp host. Leave its providers and routes enabled.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Panel.Operations;
using SampleApp.Editorial;
using SampleApp.Models;
using Microsoft.Extensions.DependencyInjection;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class PanelOperationsGuideTest(QueuedBlogApp app) : IClassFixture<QueuedBlogApp>
{
    [Fact]
    public async Task Exercise()
    {
        var author = await app.SignUp("report@planner.test");
        await app.SignUp("owner@planner.test");
        await app.SignUp("reviewer@planner.test");
        Task<long> Id(string name) => app.Run(async () => (await User.Where(u => u.Email == name + "@planner.test").FirstOrFail()).Id);
        var (a, b, c) = (await Id("owner"), await Id("report"), await Id("reviewer"));
        var team = (await app.Run(() => EditorialTeam.Seed("Reports", a, b, c))).TeamId;
        var page = await LiveDriver.Find(author, $"/editorial/{team}/operations", "panel::operations");
        var worker = app.Services.GetRequiredService<Worker>();
        async Task<string> Queue()
        {
            (await page.Call("QueueReport")).EnsureSuccessStatusCode();
            return "ops.report." + page.Data["ReportTicket"]!.GetValue<string>();
        }
        Task<bool> Has(string key) => app.Run(() => Cache.Store("database").Has(key));
        (await page.Call("SaveReport")).EnsureSuccessStatusCode();
        await app.Run(() => ReportJob.ScheduleSaved("editorial", team.ToString(), b.ToString()));
        Assert.True(await worker.RunNext("default"));
        var scheduled = await LiveDriver.Find(author, $"/editorial/{team}/operations", "panel::operations");
        Assert.True(await Has("ops.report." + scheduled.Data["ReportTicket"]!.GetValue<string>() + ".result"));
        var first = await Queue();
        Assert.True(await Has(first));
        Assert.True(await worker.RunNext("default"));
        Assert.True(await Has(first + ".result"));
        await app.Run(async () =>
        {
            var cache = Cache.Store("database");
            var request = (await cache.Get<System.Text.Json.Nodes.JsonObject>(first))!;
            request["expires"] = DateTimeOffset.UtcNow.AddSeconds(-1);
            await cache.Put(first, request);
        });
        (await page.Call("CollectReport")).EnsureSuccessStatusCode();
        Assert.Contains("Report expired", page.Html);
        var cancelled = await Queue();
        (await page.Call("CancelReport")).EnsureSuccessStatusCode();
        Assert.False(await Has(cancelled));
        Assert.True(await worker.RunNext("default"));
        Assert.False(await Has(cancelled + ".result"));
        var second = await Queue();
        await app.Run(() => DB.Table("editorial_teams").Where("id", team).Update(new { editor_id = a }));
        Assert.True(await worker.RunNext("default"));
        Assert.False(await Has(second + ".result"));
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await page.Call("CollectReport")).StatusCode);
    }
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~PanelOperationsGuideTest
```

The scheduled export and first immediate export produce results. The expired ticket reports an error. A cancelled job and a revoked user produce no downloadable result. Collection after revocation returns 403.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Panel.Operations`. The linked declarations include implementation details and any additional members.

<a name="api-dashboardwidget"></a>

### [`DashboardWidget`](../src/DotBlaze.Panel.Operations/Dashboard.cs)

```text
DashboardWidget(string Id, Func<Task<bool>> Allowed, Func<Task<IHtmlContent>> Render)
```

<a name="api-plannerplugin"></a>

### [`PlannerPlugin`](../src/DotBlaze.Panel.Operations/Dashboard.cs)

```text
string GetId()
Task<bool> Enabled(string scope)
Task Configure(string scope, bool enabled)
```

<a name="api-operationscomponent"></a>

### [`OperationsComponent`](../src/DotBlaze.Panel.Operations/Dashboard.cs)

```text
Task ConfigurePlugin(string id, bool enabled)
Task PageBoard(int delta)
Task MoveResource(string id, long revision, string lane)
Task OrderSibling(string id, int direction)
```

<a name="api-workspace"></a>

### [`Workspace`](../src/DotBlaze.Panel.Operations/Operations.cs)

```text
Workspace(string Scope, string Actor, Documents Documents, Func<Task<bool>> CanReview)
(string Name, Uri Endpoint)? Webhook
```

<a name="api-operationsplugin"></a>

### [`OperationsPlugin`](../src/DotBlaze.Panel.Operations/Operations.cs)

```text
OperationsPlugin(Func<Workspace> resolve)
string GetId()
```

<a name="api-operationscomponent-operations"></a>

### [`OperationsComponent`](../src/DotBlaze.Panel.Operations/Operations.cs) (Operations)

```text
OperationsComponent(PanelRuntime runtime)
void Compare(string subject)
Task Updating(string property, object? value)
Task RetryWebhook(long id)
Task Decide(string subject, long version, string action)
Task RestoreRevision(string subject)
Task Attachment(string subject)
void Older()
void Newer()
Task SaveReport()
Task Export()
```

<a name="api-card"></a>

### [`Card`](../src/DotBlaze.Panel.Operations/Planner.cs)

```text
Card(string Id, string Name, string Lane, string? Parent, DateOnly Start, DateOnly End, string? After)
```

<a name="api-layout"></a>

### [`Layout`](../src/DotBlaze.Panel.Operations/Planner.cs)

```text
Layout(string[] Widgets, string Palette, string Font, string Density, int Width, bool Dark = false)
```

<a name="api-plugininfo"></a>

### [`PluginInfo`](../src/DotBlaze.Panel.Operations/Planner.cs)

```text
PluginInfo(string Id, string Version, string Dependencies, bool Enabled, bool Missing, bool Configurable)
```

<a name="api-planner"></a>

### [`Planner`](../src/DotBlaze.Panel.Operations/Planner.cs)

```text
Card[] Change(Card[] cards, Card edit, int position)
```

<a name="api-operationscomponent-planner"></a>

### [`OperationsComponent`](../src/DotBlaze.Panel.Operations/Planner.cs) (Planner)

```text
bool ValidAccent(string color, bool dark)
Task TogglePlanner()
IEnumerable<(Card Card, int Depth)> Tree
Task Branch(string id)
Task Resize(string widget)
Task Position(string widget, int index)
Task PreviewDates(string id)
Task SaveLayout()
Task ResetLayout()
Task Promote(string widget)
Task AddCard()
Task Move(string id, string lane, int position)
Task Reparent(string id)
Task Shift(string id)
Task Reschedule(string id)
```

<a name="api-plannerstore"></a>

### [`PlannerStore`](../src/DotBlaze.Panel.Operations/PlannerStore.cs)

```text
PlannerStore(string scope)
Task<Card[]> All()
Task<Card[]> Branch(string? parent)
Task<Card[]> Lane(string lane, int offset, int size)
Task<Card[]> Period(DateOnly from, DateOnly to)
Task<Card[]> Search(string text)
Task<long> Revision()
Task Save(Card[] cards, long revision)
```

<a name="api-boarditem"></a>

### [`BoardItem`](../src/DotBlaze.Panel.Operations/PlannerStore.cs)

```text
BoardItem(string Id, string Title, string Lane, long Revision)
```

<a name="api-resourceboard-t"></a>

### [`ResourceBoard<T>`](../src/DotBlaze.Panel.Operations/PlannerStore.cs)

```text
ResourceBoard<T>(IReadOnlyList<string> lanes, Func<string, int, int, Task<IEnumerable<T>>> query, Func<T, BoardItem> project, Func<string, Task<T>> resolve, Func<T, string, Task<bool>> allowed, Func<T, long, string, int, Task<bool>> update)
Task<BoardItem[]> Page(string lane, int offset, int size)
Task Move(string id, long revision, string lane, int position)
```

<a name="api-reportselection"></a>

### [`ReportSelection`](../src/DotBlaze.Panel.Operations/ReportJob.cs)

```text
ReportSelection(Definition Definition, string Column, string Format, string Source = "published")
```

<a name="api-reportjob"></a>

### [`ReportJob`](../src/DotBlaze.Panel.Operations/ReportJob.cs)

```text
Task ScheduleSaved(string panel, string tenant, string user)
Task Handle()
```

<a name="api-operationscomponent-reportjob"></a>

### [`OperationsComponent`](../src/DotBlaze.Panel.Operations/ReportJob.cs) (ReportJob)

```text
void NextStep()
void PreviousStep()
Task QueueReport()
Task CancelReport()
Task CollectReport()
```

<a name="api-assistantresult"></a>

### [`AssistantResult`](../src/DotBlaze.Panel.Operations/WorkspaceTools.cs)

```text
AssistantResult(string Text, string[] Sources)
```

<a name="api-assistant"></a>

### [`Assistant`](../src/DotBlaze.Panel.Operations/WorkspaceTools.cs)

```text
Assistant(Func<string, Task<string>> Ask, Func<string, Task<string>> Prepare, Func<string, Task> Confirm)
```

<a name="api-operationscomponent-workspacetools"></a>

### [`OperationsComponent`](../src/DotBlaze.Panel.Operations/WorkspaceTools.cs) (WorkspaceTools)

```text
Task EditLabel(string key)
Task SetTranslation()
Task ResetTranslation()
Task PublishTheme(int index)
Task Ask()
Task PrepareDraft()
Task ConfirmDraft()
```

<a name="troubleshooting"></a>

## Troubleshooting

- **No result yet.** Check that the worker consumes the correct queue and can access the same database cache. Inspect its actor and tenant initialization.
- **Result no longer available.** Verify expiry, cancellation and current record visibility. Queue a new report only after successful authorization.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/PlannerTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~ReportWorkerTest.Worker_does
```

[Grouped reports and exports](report.md) · [Document revisions and approval](document.md) · [Event triggers and retryable actions](automation.md)
