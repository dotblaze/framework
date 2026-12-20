using System.Text.Json;
using System.Security.Cryptography;
using DotBlaze.Document;
using DotBlaze.Report;
using DotBlaze.Settings;

namespace DotBlaze.Panel.Operations;

public sealed record ReportSelection(Definition Definition, string Column, string Format, string Source = "published")
{
    internal async Task<Cell[]> Evaluate(Documents documents, CancellationToken token = default,
        Func<Task<bool>>? active = null)
    {
        if (Format is not ("html" or "pdf" or "xlsx")) throw new ArgumentException("Invalid report format.");
        async IAsyncEnumerable<IEnumerable<Revision>> Pages()
        {
            await foreach (var page in documents.ReportPages(Source, Definition.Group, Definition.Filter, token))
            {
                if (active != null && !await active()) throw new OperationCanceledException();
                yield return page;
            }
        }
        return await new Dataset<Revision>(Pages(),
            new() { ["category"] = r => r.Category, ["document"] = r => r.DocumentKey, ["stage"] = r => r.Stage }, r => r.Amount)
            .Pivot(Definition, Column == "none" ? null : Column, token: token);
    }
}

public sealed class ReportJob : Job, IShouldQueue
{
    internal static CacheRepository Store => Cache.Store(Config.Get<string>("operations.report_store") ??
        (Config.Get<string>("queue.default") == "database" ? "database" : null));
    public string Ticket { get; set; } = "";
    internal sealed record Request(string Panel, string? Tenant, string User, string Scope, string Actor,
        ReportSelection Selection, DateTimeOffset Expires);
    internal sealed record Result(string Digest, byte[] Content, string Name, string ContentType);
    internal string Key => Guid.TryParseExact(Ticket, "N", out _) ? "ops.report." + Ticket : throw new AuthorizationException();
    internal static string Digest(Cell[] cells) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(cells)));

    internal static async Task<Cell[]> Evaluate(Request request, CancellationToken token = default, Func<Task<bool>>? active = null)
    {
        var current = OperationsPlugin.Current;
        if (request.Expires <= DateTimeOffset.UtcNow || Auth.Id()?.ToString() != request.User ||
            current.Scope != request.Scope || current.Actor != request.Actor) throw new AuthorizationException();
        return await request.Selection.Evaluate(current.Documents, token, active);
    }

    public static Task ScheduleSaved(string panel, string tenant, string user) => Auth.RunAs(user, async () =>
    {
        await Facade.Resolve<PanelRuntime>().Initialize(panel, tenant);
        var workspace = OperationsPlugin.Current;
        var scope = OperationsComponent.PersonalScope(workspace);
        var saved = await new Setting<ReportSelection>("operations.report", new(new("category"), "none", "xlsx"), scope: scope).ReadFresh();
        if (!saved.Overridden) return;
        await Enqueue(panel, tenant, workspace, saved.Value);
    });

    internal static async Task<string> Enqueue(string panel, string? tenant, Workspace workspace, ReportSelection selection)
    {
        var job = new ReportJob { Ticket = Guid.NewGuid().ToString("N") };
        var ttl = TimeSpan.FromMinutes(15);
        var request = new Request(panel, tenant, Auth.Id()?.ToString() ?? throw new AuthorizationException(),
            workspace.Scope, workspace.Actor, selection, DateTimeOffset.UtcNow.Add(ttl));
        await Store.Put(job.Key, request, ttl);
        await job.Dispatch();
        var latest = new Setting<string>("operations.report.ticket", "", scope: OperationsComponent.PersonalScope(workspace));
        await latest.Set(job.Ticket, (await latest.ReadFresh()).Revision);
        return job.Ticket;
    }

    public override async Task Handle()
    {
        var request = await ReportJob.Store.Get<Request>(Key);
        if (request == null || request.Expires <= DateTimeOffset.UtcNow) return;
        async Task Render()
        {
            await Facade.Resolve<PanelRuntime>().Initialize(request.Panel, request.Tenant);
            async Task<bool> Active() => request.Expires > DateTimeOffset.UtcNow && await Store.Has(Key);
            Cell[] cells;
            try { cells = await Evaluate(request, Cancellation, Active); }
            catch (OperationCanceledException) when (!Cancellation.IsCancellationRequested) { return; }
            if (!await Active()) return;
            var file = Renderer.Export(cells, request.Selection.Format, Cancellation);
            var remaining = request.Expires - DateTimeOffset.UtcNow;
            if (remaining > TimeSpan.Zero && await Active())
                await ReportJob.Store.Put(Key + ".result", new Result(Digest(cells), file.Content, file.Name, file.ContentType), remaining);
        }
        // The sync driver runs inside the user's request. Preserve its session and HTTP context.
        if (Auth.Id()?.ToString() == request.User) await Render();
        else await Auth.RunAs(request.User, Render);
    }
}

public sealed partial class OperationsComponent
{
    [Locked] public string? ReportTicket { get; set; }
    [Locked] public int Step { get; set; } = 1;
    public void NextStep() => Step = Math.Min(3, Step + 1);
    public void PreviousStep() => Step = Math.Max(1, Step - 1);
    Setting<string> Latest => new("operations.report.ticket", "", scope: Personal);
    async Task LoadTicket()
    {
        var id = (await Latest.ReadFresh()).Value;
        if (Guid.TryParseExact(id, "N", out _) && await ReportJob.Store.Has(new ReportJob { Ticket = id }.Key))
            ReportTicket = id;
    }
    public string Source { get; set; } = "published";
    ReportSelection Selection => new(new(Group, Filter, Measure), Column, Format, Source);

    public async Task QueueReport()
    {
        ReportTicket = await ReportJob.Enqueue(PanelId, TenantKey, Current, Selection);
        Message = "Report requested. Download within 15 minutes.";
    }

    public async Task CancelReport()
    {
        var key = new ReportJob { Ticket = ReportTicket ?? "" }.Key;
        if (await ReportJob.Store.Get<ReportJob.Request>(key) is { } request)
        {
            CheckOwner(request);
            await ReportJob.Store.Forget(key);
            await ReportJob.Store.Forget(key + ".result");
        }
        ReportTicket = null;
        Message = "Report cancelled.";
    }

    void CheckOwner(ReportJob.Request request)
    {
        if (request.Panel != PanelId || request.Tenant != TenantKey || request.User != Auth.Id()?.ToString() ||
            request.Scope != Current.Scope || request.Actor != Current.Actor) throw new AuthorizationException();
    }

    public async Task CollectReport()
    {
        var key = new ReportJob { Ticket = ReportTicket ?? "" }.Key;
        var request = await ReportJob.Store.Get<ReportJob.Request>(key);
        if (request == null || request.Expires <= DateTimeOffset.UtcNow)
        {
            ReportTicket = null;
            Message = "Report expired. Request it again.";
            return;
        }
        CheckOwner(request);
        var result = await ReportJob.Store.Get<ReportJob.Result>(key + ".result");
        if (result == null) { Message = "Report pending."; return; }
        if (ReportJob.Digest(await ReportJob.Evaluate(request)) != result.Digest)
        {
            Message = "Report data changed. Request it again.";
            return;
        }
        if (request.Expires <= DateTimeOffset.UtcNow || !await ReportJob.Store.Has(key))
        {
            ReportTicket = null;
            Message = "Report expired. Request it again.";
            return;
        }
        Download(result.Content, result.Name, result.ContentType);
    }
}
