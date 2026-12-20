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
    public Func<Task<bool>>? MayConfigure { get; init; }
    public Setting<string>? Heading { get; init; }
    public Assistant? Assistant { get; init; }
    public string? SupportPath { get; init; }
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
    [Locked] public long ReportVersion { get; set; }
    public string? Message { get; private set; }
    public List<Revision> Items { get; private set; } = [];
    public Cell[] Preview { get; private set; } = [];
    public string? SupportPath => CanConfigure && Current.SupportPath is { } path && path.StartsWith('/') &&
        !path.StartsWith("//") && !path.Contains('\\') ? path : null;
    public string Actor { get; private set; } = "";
    public bool Reviewer { get; private set; }
    public override string View => "/Views/Operations/Workspace.blade.html";
    Workspace Current => OperationsPlugin.Current;
    Setting<ReportSelection> Saved => new("operations.report", new(new("category"), "none", "xlsx"), scope: Personal);
    string Personal => "ops:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(Current.Scope + "/" + Current.Actor)));

    public override async Task Mount()
    {
        await Hydrate();
        await MountTools();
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
    }
    public override Task Updating(string property, object? value)
    {
        if (value == null) throw new LiveException("Panel state cannot be null.");
        return Task.CompletedTask;
    }

    public override async Task Rendering()
    {
        Items = await Current.Documents.List();
        try { Preview = await Report(Items); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { Preview = []; Message = e.Message; }
        await RenderLayout();
    }

    public async Task Decide(string subject, long version, string action)
    {
        try { await Current.Documents.Decide(subject, version, action, Reason); Message = "Decision saved."; Reason = ""; }
        catch (StaleDecision e) { Message = e.Message; }
        catch (ArgumentException e) { Message = e.Message; }
    }

    public async Task Attachment(string subject)
    {
        await using var file = await Current.Documents.Download(subject);
        using var output = new MemoryStream();
        await file.CopyToAsync(output);
        Download(output.ToArray(), "attachment.bin");
    }

    Task<Cell[]> Report(IEnumerable<Revision> items) => Selection.Evaluate(items);

    public async Task SaveReport()
    {
        await Report(await Current.Documents.List());
        await Saved.Set(Selection, ReportVersion);
        ReportVersion++;
        Message = "Report saved.";
    }

    public async Task Export()
    {
        var result = Renderer.Export(await Report(await Current.Documents.List()), Format);
        Download(result.Content, result.Name, result.ContentType);
    }
}
