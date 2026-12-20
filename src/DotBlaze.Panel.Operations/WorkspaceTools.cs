using DotBlaze.Settings;

namespace DotBlaze.Panel.Operations;

public sealed record Assistant(Func<string, Task<string>> Ask, Func<string, Task<string>> Prepare, Func<string, Task> Confirm);

public sealed partial class OperationsComponent
{
    [Locked] public long ThemeRevision { get; set; }
    [Locked] public long LabelRevision { get; set; }
    [Locked] public string? PreviewId { get; set; }
    [Locked] public string Answer { get; set; } = "";
    public string Question { get; set; } = "";
    public string Translation { get; set; } = "";
    public string Heading { get; private set; } = "Approval queue";
    public bool CanConfigure { get; private set; }
    public bool HasAssistant => Current.Assistant != null;
    public bool HasTranslation => Current.Heading != null;
    public Layout[] History { get; private set; } = [];

    string Shared => "theme:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(Current.Scope)));
    Setting<Layout[]> Themes => new("operations.themes", [], items => items != null && items.All(ValidLayout), Shared);
    async Task InitTools()
    {
        CanConfigure = Current.MayConfigure != null && await Current.MayConfigure();
        if (Current.Heading is { } label) Heading = (await label.Read()).Value;
        if (CanConfigure) History = (await Themes.Read(recoverInvalid: true)).Value;
    }
    async Task MountTools()
    {
        ThemeRevision = (await Themes.Read(recoverInvalid: true)).Revision;
        if (Current.Heading is { } label && CanConfigure)
        {
            var saved = await label.Read();
            (Translation, LabelRevision) = (saved.Value, saved.Revision);
        }
    }
    public async Task SetTranslation()
    {
        if (!CanConfigure || Current.Heading is not { } label) throw new AuthorizationException();
        if (string.IsNullOrWhiteSpace(Translation) || Translation.Length > 100) { Message = "Enter a short heading."; return; }
        await label.Set(Translation, LabelRevision);
        LabelRevision++;
        Heading = Translation;
        Message = "Translation saved.";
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
        Answer = await assistant.Ask(Question);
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
