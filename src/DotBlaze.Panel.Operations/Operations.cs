using DotBlaze.Document;
using DotBlaze.Report;
using DotBlaze.Settings;
using DotBlaze.Workflow;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

[assembly: DotBlaze.DotBlazePackage]
namespace DotBlaze.Panel.Operations;

public sealed class OperationsProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config) =>
        services.AddMvcCore().AddApplicationPart(typeof(OperationsProvider).Assembly);
}

public sealed record Workspace(string Scope, string Actor, Documents Documents, Func<Task<bool>> CanReview)
{
    public Func<string, Task<bool>>? MayUseWidget { get; init; }
    public IReadOnlyList<DashboardWidget> Widgets { get; init; } = [];
    public IResourceBoard? Board { get; init; }
    public Func<Task<bool>>? MayConfigure { get; init; }
    public IReadOnlyDictionary<string, Setting<string>> Labels { get; init; } = new Dictionary<string, Setting<string>>();
    public IReadOnlyCollection<string> MissingLabels { get; init; } = [];
    public Func<string, Task>? TranslationAudit { get; init; }
    public Setting<string>? Heading { get; init; }
    // Bind one destination unique to this workspace. Do not share destination keys across tenants.
    public (string Name, Uri Endpoint)? Webhook { get; init; }
    public Assistant? Assistant { get; init; }
    public string? SupportPath { get; init; }
    public string? ToolsPath { get; init; }
}
public sealed class OperationsPlugin(Func<Workspace> resolve) : Contracts.IPlugin
{
    public string GetId() => "operations";
    public void Register(Panel panel) => panel.Pages(typeof(OperationsPage));
    internal static Workspace Current => PanelContext.Current.Panel?.GetPlugin("operations") is OperationsPlugin plugin
        ? plugin.ResolveWorkspace() : throw new AuthorizationException();
    Workspace ResolveWorkspace() => resolve();
}

public sealed class OperationsPage : Pages.Page
{
    public override string Slug => "operations";
    public override string Title => "Operations";
    public override string? View => "/Views/Operations/Page.blade.html";
}

[LiveName("panel::operations")]
public sealed partial class OperationsComponent(PanelRuntime runtime) : LiveComponent
{
    [Locked] public string PanelId { get; set; } = "";
    [Locked] public string? TenantKey { get; set; }
    public string Reason { get; set; } = "";
    public string Group { get; set; } = "category";
    public string Column { get; set; } = "none";
    public string Measure { get; set; } = "sum";
    public string Filter { get; set; } = "";
    public string Format { get; set; } = "xlsx";
    public bool UnicodePdfAvailable => ReportSelection.PdfDirectory != null;
    [Locked] public long ReportVersion { get; set; }
    public string? Message { get; private set; }
    public List<Revision> Items { get; private set; } = [];
    public Cell[] Preview { get; private set; } = [];
    public string? ToolsPath => Current.ToolsPath is { } path && path.StartsWith('/') &&
        !path.StartsWith("//") && !path.Contains('\\') && !path.Any(char.IsControl) ? path : null;
    public string? SupportPath => CanConfigure && Current.SupportPath is { } path && path.StartsWith('/') &&
        !path.StartsWith("//") && !path.Contains('\\') ? path : null;
    public string Actor { get; private set; } = "";
    [Locked] public string? Compared { get; set; }
    public Revision? Previous { get; private set; }
    public void Compare(string subject) => Compared = subject == Compared ? null : subject;
    public bool Reviewer { get; private set; }
    public override string View => "/Views/Operations/Workspace.blade.html";
    Workspace Current => OperationsPlugin.Current;
    Setting<ReportSelection> Saved => new("operations.report", new(new("category"), "none", "xlsx"), scope: Personal);
    string Personal => PersonalScope(Current);
    internal static string PersonalScope(Workspace current) => "ops:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(current.Scope + "/" + current.Actor)));

    public override async Task Mount()
    {
        await Hydrate();
        await MountTools();
        await LoadTicket();
        var saved = await Saved.Read();
        var definition = saved.Value.Definition;
        (Group, Filter, Measure, ReportVersion) = (definition.Group, definition.Filter ?? "", definition.Measure, saved.Revision);
        (Column, Format, Source) = (saved.Value.Column, saved.Value.Format, saved.Value.Source ?? "published");
        await LoadLayout();
    }
    public override async Task Hydrate()
    {
        await runtime.Initialize(PanelId, TenantKey);
        Actor = Current.Actor;
        Reviewer = await Current.CanReview();
        await InitTools();
        await InitPlanner();
    }
    public override Task Updating(string property, object? value)
    {
        if (value == null) throw new LiveException("Panel state cannot be null.");
        return Task.CompletedTask;
    }

    public override async Task Rendering()
    {
        Items = await Current.Documents.Page(Offset, 51);
        More = Items.Count > 50;
        if (More) Items.RemoveAt(50);
        if (Items.Any(i => i.Subject == Compared)) Previous = await Current.Documents.Previous(Compared!);
        else Compared = null;
        try { Preview = await Selection.Evaluate(Current.Documents); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { Preview = []; Message = e.Message; }
        if (CanConfigure && Current.Webhook is { } target)
            Deliveries = await Outbox(target).Recent(target.Name);
        await RenderLayout();
    }

    public List<Webhook.Delivery>? Deliveries { get; private set; }
    static Webhook.Outbox Outbox((string Name, Uri Endpoint) target) =>
        new(new Dictionary<string, Uri> { [target.Name] = target.Endpoint });

    public async Task RetryWebhook(long id)
    {
        if (!CanConfigure || Current.Webhook is not { } target) throw new AuthorizationException();
        var box = Outbox(target);
        if (!(await box.Recent(target.Name, failuresOnly: true)).Any(d => d.Id == id)) throw new AuthorizationException();
        await box.Send(id, replay: true);
    }

    public async Task Decide(string subject, long version, string action)
    {
        try { await Current.Documents.Decide(subject, version, action, Reason); Message = "Decision saved."; Reason = ""; }
        catch (StaleDecision e) { Message = e.Message; }
        catch (ArgumentException e) { Message = e.Message; }
    }

    public async Task RestoreRevision(string subject)
    {
        await Current.Documents.Restore(subject);
        Message = "New revision submitted for review.";
    }

    public async Task Attachment(string subject)
    {
        await using var file = await Current.Documents.Download(subject);
        using var output = new MemoryStream();
        await file.CopyToAsync(output);
        Download(output.ToArray(), "attachment.bin");
    }

    [Locked] public int Offset { get; set; }
    public bool More { get; private set; }
    public void Older() => Offset = checked(Offset + 50);
    public void Newer() => Offset = Math.Max(0, Offset - 50);

    public async Task SaveReport()
    {
        var selection = Selection;
        var cells = await selection.Evaluate(Current.Documents);
        if (selection.FormatError(cells) is { } error) { Message = error; return; }
        await Saved.Set(selection, ReportVersion);
        ReportVersion++;
        Message = "Report saved.";
    }

    public async Task Export()
    {
        var selection = Selection;
        var cells = await selection.Evaluate(Current.Documents);
        if (selection.FormatError(cells) is { } error) { Message = error; return; }
        var result = await selection.Export(cells);
        Download(result.Content, result.Name, result.ContentType);
    }
}
