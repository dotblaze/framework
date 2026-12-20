using System.Text.Json;
using System.Security.Cryptography;
using DotBlaze.Document;
using DotBlaze.Report;
using DotBlaze.Settings;

namespace DotBlaze.Panel.Operations;

public sealed record ReportSelection(Definition Definition, string Column, string Format, string Source = "published")
{
    internal async Task<Cell[]> Evaluate(Documents documents)
    {
        if (Format is not ("html" or "pdf" or "xlsx")) throw new ArgumentException("Invalid report format.");
        IEnumerable<Revision> rows = await documents.ReportRows(Source, Definition.Group, Definition.Filter);
        if (rows.Count() > 10000) throw new InvalidOperationException("Narrow the report.");
        return await new Dataset<Revision>(() => Task.FromResult(rows),
            new() { ["category"] = r => r.Category, ["document"] = r => r.DocumentKey, ["stage"] = r => r.Stage }, r => r.Amount)
            .Pivot(Definition, Column == "none" ? null : Column);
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

    internal static async Task<Cell[]> Evaluate(Request request)
    {
        var current = OperationsPlugin.Current;
        if (request.Expires <= DateTimeOffset.UtcNow || Auth.Id()?.ToString() != request.User ||
            current.Scope != request.Scope || current.Actor != request.Actor) throw new AuthorizationException();
        return await request.Selection.Evaluate(current.Documents);
    }

    public override async Task Handle()
    {
        var request = await ReportJob.Store.Get<Request>(Key);
        if (request == null || request.Expires <= DateTimeOffset.UtcNow) return;
        async Task Render()
        {
            await Facade.Resolve<PanelRuntime>().Initialize(request.Panel, request.Tenant);
            var cells = await Evaluate(request);
            var file = Renderer.Export(cells, request.Selection.Format);
            var remaining = request.Expires - DateTimeOffset.UtcNow;
            if (remaining > TimeSpan.Zero)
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
        var id = (await Latest.Read()).Value;
        if (Guid.TryParseExact(id, "N", out _) && await ReportJob.Store.Has(new ReportJob { Ticket = id }.Key))
            ReportTicket = id;
    }
    public string Source { get; set; } = "published";
    ReportSelection Selection => new(new(Group, Filter, Measure), Column, Format, Source);

    public async Task QueueReport()
    {
        var job = new ReportJob { Ticket = Guid.NewGuid().ToString("N") };
        var ttl = TimeSpan.FromMinutes(15);
        var request = new ReportJob.Request(PanelId, TenantKey, Auth.Id()?.ToString() ?? throw new AuthorizationException(),
            Current.Scope, Current.Actor, Selection, DateTimeOffset.UtcNow.Add(ttl));
        await ReportJob.Store.Put(job.Key, request, ttl);
        await job.Dispatch();
        await Latest.Set(job.Ticket, (await Latest.Read()).Revision);
        ReportTicket = job.Ticket;
        Message = "Report requested. Download within 15 minutes.";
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
        if (request.Panel != PanelId || request.Tenant != TenantKey) throw new AuthorizationException();
        var result = await ReportJob.Store.Get<ReportJob.Result>(key + ".result");
        if (result == null) { Message = "Report pending."; return; }
        if (ReportJob.Digest(await ReportJob.Evaluate(request)) != result.Digest)
        {
            Message = "Report data changed. Request it again.";
            return;
        }
        Download(result.Content, result.Name, result.ContentType);
    }
}
