using DotBlaze.Settings;

namespace DotBlaze.Panel.Operations;

public sealed record AssistantResult(string Text, string[] Sources);
public sealed record Assistant(Func<string, Task<string>> Ask, Func<string, Task<string>> Prepare, Func<string, Task> Confirm)
{
    public Func<string, Task<AssistantResult>>? Search { get; init; }
}

public sealed partial class OperationsComponent
{
    [Locked] public long ThemeRevision { get; set; }
    [Locked] public long LabelRevision { get; set; }
    [Locked] public string? PreviewId { get; set; }
    [Locked] public string Answer { get; set; } = "";
    public string Question { get; set; } = "";
    [Locked] public string[] Sources { get; set; } = [];
    [Locked] public string LabelKey { get; set; } = "queue";
    public bool MissingTranslation { get; private set; }
    public string[] LabelKeys => Current.Labels.Keys.ToArray();
    public string ReportsHeading { get; private set; } = "Document reports";
    Setting<string>? Label => Current.Labels.GetValueOrDefault(LabelKey) ?? (LabelKey == "queue" ? Current.Heading : null);
    public string Translation { get; set; } = "";
    public string Heading { get; private set; } = "Approval queue";
    public bool CanConfigure { get; private set; }
    public bool HasAssistant => Current.Assistant != null;
    public bool HasTranslation => Current.Heading != null || Current.Labels.Count > 0;
    public Layout[] History { get; private set; } = [];

    string Shared => "theme:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(Current.Scope)));
    Setting<Layout[]> Themes => new("operations.themes", [], items => items != null && items.All(ValidLayout), Shared);
    async Task InitTools()
    {
        CanConfigure = Current.MayConfigure != null && await Current.MayConfigure();
        if ((Current.Labels.GetValueOrDefault("queue") ?? Current.Heading) is { } label)
            Heading = (await label.ReadFresh()).Value;
        if (CanConfigure && Label is { } selected)
            MissingTranslation = Current.MissingLabels.Contains(LabelKey) && !(await selected.ReadFresh()).Overridden;
        if (Current.Labels.TryGetValue("reports", out var reports)) ReportsHeading = (await reports.ReadFresh()).Value;
        if (CanConfigure) History = (await Themes.Read(recoverInvalid: true)).Value;
    }
    async Task MountTools()
    {
        ThemeRevision = (await Themes.Read(recoverInvalid: true)).Revision;
        if (Label is { } label && CanConfigure)
        {
            var saved = await label.ReadFresh();
            (Translation, LabelRevision) = (saved.Value, saved.Revision);
        }
    }
    public async Task EditLabel(string key)
    {
        if (!CanConfigure || !Current.Labels.TryGetValue(key, out var label)) throw new AuthorizationException();
        var saved = await label.ReadFresh();
        (LabelKey, Translation, LabelRevision) = (key, saved.Value, saved.Revision);
        MissingTranslation = Current.MissingLabels.Contains(key) && !saved.Overridden;
    }

    public Task SetTranslation() => SaveLabel(false);
    public Task ResetTranslation() => SaveLabel(true);
    async Task SaveLabel(bool reset)
    {
        if (!CanConfigure || Label is not { } label) throw new AuthorizationException();
        if (!reset && (string.IsNullOrWhiteSpace(Translation) || Translation.Length > 100)) { Message = "Enter a short heading."; return; }
        try
        {
            await DB.Transaction(async () =>
            {
                if (reset) await label.Reset(LabelRevision);
                else await label.Set(Translation, LabelRevision);
                if (Current.TranslationAudit != null) await Current.TranslationAudit(LabelKey);
            });
        }
        catch (StaleSettingException e) { Message = e.Message; return; }
        catch (ArgumentException) { Message = "Check translation placeholders."; return; }
        var saved = await label.ReadFresh();
        (Translation, LabelRevision) = (saved.Value, saved.Revision);
        await InitTools();
        Message = reset ? "Translation reset." : "Translation saved.";
    }
    public async Task PublishTheme(int index)
    {
        if (!Available || !CanConfigure) throw new AuthorizationException();
        var selected = index == -1 ? new Layout(Default.Widgets, Palette, Font, Density, Width, Dark)
            : index >= 0 && index < History.Length ? History[index] : throw new ArgumentException("Unknown theme.");
        if (!ValidLayout(selected)) { Message = "Check the theme settings and color contrast."; return; }
        // Widget order stays personal.
        History = [selected, .. History.Take(9)];
        await Themes.Set(History, ThemeRevision);
        ThemeRevision++;
        await LoadLayout();
        Message = "Workspace default updated.";
    }
    public async Task Ask()
    {
        if (Current.Assistant is not { } assistant) throw new AuthorizationException();
        if (string.IsNullOrWhiteSpace(Question) || Question.Length > 200) { Message = "Enter a short question."; return; }
        PreviewId = null;
        var result = assistant.Search == null ? new AssistantResult(await assistant.Ask(Question), []) : await assistant.Search(Question);
        Answer = result.Text;
        Sources = result.Sources.Where(p => p.StartsWith('/') && !p.StartsWith("//") && !p.Contains('\\') && !p.Any(char.IsControl)).Take(5).ToArray();
        if (Answer.Length == 0) Message = "No matching sources.";
    }
    public async Task PrepareDraft()
    {
        if (Current.Assistant is not { } assistant || string.IsNullOrWhiteSpace(Answer)) throw new AuthorizationException();
        PreviewId = await assistant.Prepare(Answer);
    }
    public async Task ConfirmDraft()
    {
        if (Current.Assistant is not { } assistant || PreviewId == null) throw new AuthorizationException();
        await assistant.Confirm(PreviewId);
        PreviewId = null;
        Message = "Draft saved.";
    }
}
