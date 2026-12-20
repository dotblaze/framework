using DotBlaze.Settings;
using DotBlaze.Panel.Contracts;
using Microsoft.AspNetCore.Html;

namespace DotBlaze.Panel.Operations;

public sealed record DashboardWidget(string Id, Func<Task<bool>> Allowed, Func<Task<IHtmlContent>> Render);
public interface IManagedPlugin : IPlugin
{
    IReadOnlyList<string> Requires { get; }
    Task<bool> Enabled(string scope);
    Task Configure(string scope, bool enabled);
}

public sealed class PlannerPlugin : IManagedPlugin
{
    public string GetId() => "planner";
    public void Register(Panel panel) { }
    public IReadOnlyList<string> Requires => ["operations"];
    static Setting<bool> State(string scope) => new("plugins.planner", true, scope: scope);
    public async Task<bool> Enabled(string scope) => (await State(scope).Read()).Value;
    public async Task Configure(string scope, bool enabled)
    {
        var setting = State(scope);
        await setting.Set(enabled, (await setting.Read()).Revision);
    }
}

public sealed partial class OperationsComponent
{
    public string[] AllowedWidgets { get; private set; } = [];
    public Dictionary<string, IHtmlContent> Custom { get; private set; } = [];
    public bool Available { get; private set; }
    IReadOnlyList<IPlugin> Installed => PanelContext.Current.Panel!.InstalledPlugins;
    bool DependenciesMet(IManagedPlugin plugin) => plugin.Requires.All(id => Installed.Any(p => p.GetId() == id));

    async Task InitPlanner()
    {
        var planner = Installed.OfType<PlannerPlugin>().SingleOrDefault();
        Available = planner == null || DependenciesMet(planner) && await planner.Enabled(Shared);
        var workspace = Current;
        var ids = Default.Widgets.ToHashSet(StringComparer.Ordinal);
        foreach (var widget in workspace.Widgets)
            if (string.IsNullOrWhiteSpace(widget.Id) || !ids.Add(widget.Id))
                throw new InvalidOperationException($"Invalid or duplicate widget ID: {widget.Id}");
        var allowed = new List<string>();
        foreach (var id in Default.Widgets)
            if (workspace.MayUseWidget == null || await workspace.MayUseWidget(id)) allowed.Add(id);
        foreach (var widget in workspace.Widgets)
            if (await widget.Allowed()) allowed.Add(widget.Id);
        AllowedWidgets = allowed.ToArray();
        Widgets = Widgets.Intersect(AllowedWidgets).ToArray();
    }
    public async Task ConfigurePlugin(string id, bool enabled)
    {
        if (!CanConfigure || Installed.SingleOrDefault(p => p.GetId() == id) is not IManagedPlugin plugin ||
            !DependenciesMet(plugin)) throw new AuthorizationException();
        await plugin.Configure(Shared, enabled);
        await InitPlanner();
    }
    async Task Inventory()
    {
        var plugins = new List<PluginInfo>();
        foreach (var p in Installed)
        {
            var managed = p as IManagedPlugin;
            var missing = managed != null && !DependenciesMet(managed);
            var enabled = !missing && (managed == null || await managed.Enabled(Shared));
            plugins.Add(new(p.GetId(), p.GetType().Assembly.GetName().Version?.ToString() ?? "",
                string.Join(", ", managed?.Requires ?? []), enabled, missing, managed != null));
        }
        Plugins = plugins.ToArray();
    }

    [Locked] public int BoardPage { get; set; }
    public bool MoreCards { get; private set; }
    public IReadOnlyList<string> Lanes => Current.Board?.Lanes ?? Planner.Lanes;
    public List<BoardItem> BoardItems { get; private set; } = [];
    public Card[] Schedule { get; private set; } = [];
    public string WindowStart { get; set; } = DateTime.UtcNow.AddDays(-7).ToString("yyyy-MM-dd");
    public DateOnly Origin { get; private set; }
    public bool HasResourceBoard => Current.Board != null;
    const int PageSize = 20;
    public async Task PageBoard(int delta)
    {
        await RequirePlanner("board");
        if (delta is -1 or 1) BoardPage = Math.Clamp(BoardPage + delta, 0, 100000);
    }
    async Task RequirePlanner(string? widget = null)
    {
        if (!Available || !(await PlannerPreference.Read()).Value ||
            (widget == null ? !AllowedWidgets.Intersect(Default.Widgets).Any() : !AllowedWidgets.Contains(widget)))
            throw new AuthorizationException();
    }
    public async Task MoveResource(string id, long revision, string lane)
    {
        await RequirePlanner("board");
        if (Current.Board is not { } board) throw new AuthorizationException();
        try { await board.Move(id, revision, lane, BoardPage * PageSize); }
        catch (StaleSettingException e) { Message = e.Message; }
    }
    async Task LoadCards()
    {
        var store = Cards;
        CardRevision = await store.Revision();
        if (Widgets.Contains("board"))
        {
            foreach (var lane in Lanes)
            {
                var offset = BoardPage * PageSize;
                var items = Current.Board is { } resource ? await resource.Page(lane, offset, PageSize + 1) :
                    (await store.Lane(lane, offset, PageSize + 1)).Select(c => new BoardItem(c.Id, c.Name, c.Lane, CardRevision)).ToArray();
                MoreCards |= items.Length > PageSize;
                BoardItems.AddRange(items.Take(PageSize));
            }
        }
        if (Widgets.Contains("tree"))
        {
            if (FindTask.Length > 0) Tasks = await store.Search(FindTask);
            else
            {
                var nodes = (await store.Branch(null)).ToList();
                for (int i = 0; i < nodes.Count; i++)
                    if (Expanded.Contains(nodes[i].Id)) nodes.AddRange(await store.Branch(nodes[i].Id));
                Tasks = nodes.ToArray();
            }
        }
        if (Widgets.Contains("schedule"))
        {
            if (!DateOnly.TryParseExact(WindowStart, "yyyy-MM-dd", out var origin) || origin.DayNumber > DateOnly.MaxValue.DayNumber - 30)
            { Message = "Choose a valid schedule start."; return; }
            Origin = origin;
            Schedule = await store.Period(origin, origin.AddDays(30));
        }
    }
    public async Task OrderSibling(string id, int direction)
    {
        await RequirePlanner("tree");
        await Edit(items =>
        {
            var card = items.SingleOrDefault(c => c.Id == id) ?? throw new AuthorizationException();
            var siblings = items.Where(c => c.Parent == card.Parent).ToArray();
            var index = Math.Clamp(Array.IndexOf(siblings, card) + Math.Sign(direction), 0, siblings.Length - 1);
            return (card, Array.IndexOf(items, siblings[index]));
        });
    }
}
