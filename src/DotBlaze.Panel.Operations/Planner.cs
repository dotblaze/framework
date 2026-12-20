using DotBlaze.Settings;

namespace DotBlaze.Panel.Operations;

public sealed record Card(string Id, string Name, string Lane, string? Parent, DateOnly Start, DateOnly End, string? After);
public sealed record Layout(string[] Widgets, string Palette, string Font, string Density, int Width, bool Dark = false);
public sealed record PluginInfo(string Id, string Version, string Dependencies, bool Enabled, bool Missing, bool Configurable);

public static class Planner
{
    public static readonly string[] Lanes = ["Planned", "Doing", "Done"];

    public static Card[] Change(Card[] cards, Card edit, int position)
    {
        if (string.IsNullOrWhiteSpace(edit.Name) || edit.Name.Length > 100 || !Lanes.Contains(edit.Lane) || edit.Start > edit.End)
            throw new ArgumentException("Invalid card or date range.");
        var next = cards.Where(c => c.Id != edit.Id).ToList();
        next.Insert(Math.Clamp(position, 0, next.Count), edit);
        var map = next.ToDictionary(c => c.Id);
        foreach (var card in next)
        {
            var depth = 0;
            for (var id = card.Parent; id != null; id = map[id].Parent)
                if (!map.ContainsKey(id) || ++depth > 6) throw new ArgumentException("Missing parent, cycle or depth exceeded.");
            HashSet<string> seen = [card.Id];
            for (var node = card; node.After != null; node = map[node.After])
                if (!seen.Add(node.After) || !map.TryGetValue(node.After, out var previous) || previous.End > node.Start)
                    throw new ArgumentException("Dependency conflict.");
        }
        return next.ToArray();
    }
}

public sealed partial class OperationsComponent
{
    static readonly Layout Default = new(["board", "tree", "schedule"], "indigo", "system-ui", "normal", 320);
    Setting<Layout> Layouts => new("operations.layout", Default, ValidLayout, Personal);
    static bool Hex(string value) => value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(char.IsAsciiHexDigit);
    public static bool ValidAccent(string color, bool dark)
    {
        if (color is "indigo" or "teal") return true;
        if (!Hex(color)) return false;
        double Channel(int index)
        {
            var value = Convert.ToInt32(color.Substring(index, 2), 16) / 255d;
            return value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4);
        }
        var light = .2126 * Channel(1) + .7152 * Channel(3) + .0722 * Channel(5);
        return (dark ? (light + .05) / .05 : 1.05 / (light + .05)) >= 4.5;
    }
    public bool Dark { get; set; }
    bool ValidLayout(Layout l) =>
        l is { Widgets: not null, Palette: not null } &&
        ValidAccent(l.Palette, l.Dark) && l.Font is "system-ui" or "serif" && l.Density is "normal" or "compact" &&
        l.Width is 260 or 320 or 420 && l.Widgets.Distinct().Count() == l.Widgets.Length && l.Widgets.All(id => Default.Widgets.Contains(id) || Current.Widgets.Any(w => w.Id == id));
    PlannerStore Cards => new(Personal);
    [Locked] public long LayoutRevision { get; set; }
    [Locked] public long CardRevision { get; set; }
    public string Palette { get; set; } = "indigo";
    public string Font { get; set; } = "system-ui";
    public string Density { get; set; } = "normal";
    public int Width { get; set; } = 320;
    [Locked] public string[] Widgets { get; set; } = [];
    public string Title { get; set; } = "";
    public string Parent { get; set; } = "";
    public string After { get; set; } = "";
    public string Start { get; set; } = DateTime.UtcNow.ToString("yyyy-MM-dd");
    public string End { get; set; } = DateTime.UtcNow.ToString("yyyy-MM-dd");
    public Card[] Tasks { get; private set; } = [];
    public PluginInfo[] Plugins { get; private set; } = [];
    [Locked] public long PreferenceRevision { get; set; }
    [Locked] public bool PlannerEnabled { get; set; } = true;
    Setting<bool> PlannerPreference => new("operations.planner", true, scope: Personal);

    public async Task TogglePlanner()
    {
        if (!Available) throw new AuthorizationException();
        await PlannerPreference.Set(!PlannerEnabled, PreferenceRevision);
    }

    [Locked] public string[] Expanded { get; set; } = [];
    public string FindTask { get; set; } = "";
    public IEnumerable<string> Catalog => AllowedWidgets.Except(Widgets);
    public IEnumerable<(Card Card, int Depth)> Tree => Visible(null, 0);
    IEnumerable<(Card, int)> Visible(string? parent, int depth)
    {
        foreach (var item in Tasks.Where(c => c.Parent == parent))
        {
            var matches = FindTask.Length > 0;
            var children = matches || Expanded.Contains(item.Id) ? Visible(item.Id, depth + 1).ToArray() : [];
            if (matches && children.Length == 0 && !item.Name.Contains(FindTask, StringComparison.OrdinalIgnoreCase)) continue;
            yield return (item, depth);
            foreach (var child in children) yield return child;
        }
    }
    public async Task Branch(string id)
    {
        await RequirePlanner("tree");
        if (!Guid.TryParseExact(id, "N", out _) || Expanded.Length >= 100 && !Expanded.Contains(id)) throw new AuthorizationException();
        Expanded = Expanded.Contains(id) ? Expanded.Where(x => x != id).ToArray() : [.. Expanded, id];
    }

    [Locked] public string[] Wide { get; set; } = [];
    [Locked] public long SizeRevision { get; set; }
    Setting<string[]> Sizes => new("operations.wide", [], ids => ids != null && ids.All(id => !string.IsNullOrWhiteSpace(id)), Personal);
    public async Task Resize(string widget)
    {
        await RequirePlanner(widget);
        if (!Widgets.Contains(widget)) throw new AuthorizationException();
        var next = Wide.Contains(widget) ? Wide.Where(w => w != widget).ToArray() : [.. Wide, widget];
        await Sizes.Set(next, SizeRevision);
    }
    public async Task Position(string widget, int index)
    {
        await RequirePlanner(widget);
        var next = Widgets.Where(w => w != widget).ToList();
        if (index >= 0) next.Insert(Math.Min(index, next.Count), widget);
        Widgets = next.ToArray();
        await SaveLayout();
    }

    public async Task PreviewDates(string id)
    {
        await RequirePlanner("schedule");
        var cards = await Cards.All();
        try
        {
            var item = cards.SingleOrDefault(c => c.Id == id) ?? throw new ArgumentException("Unknown task.");
            Planner.Change(cards, ApplyDates(item), Array.IndexOf(cards, item));
            Message = "No date or dependency conflicts.";
        }
        catch (ArgumentException e) { Message = e.Message; }
    }
    Card ApplyDates(Card item) => item with { Start = Date(Start), End = Date(End),
        Parent = string.IsNullOrEmpty(Parent) ? null : Parent, After = string.IsNullOrEmpty(After) ? null : After };

    public string ThemeStyle { get; private set; } = "";

    async Task LoadLayout()
    {
        var saved = await Layouts.Read(recoverInvalid: true);
        var layout = saved.Overridden ? saved.Value : (await Themes.Read(recoverInvalid: true)).Value.FirstOrDefault() ?? Default;
        Dark = layout.Dark;
        LayoutRevision = saved.Revision;
        (Palette, Font, Density, Width, Widgets) = (layout.Palette, layout.Font, layout.Density, layout.Width, layout.Widgets.Intersect(AllowedWidgets).ToArray());
    }
    async Task RenderLayout()
    {
        await Inventory();
        var sizes = await Sizes.Read(recoverInvalid: true);
        (Wide, SizeRevision) = (sizes.Value, sizes.Revision);
        var preference = await PlannerPreference.Read();
        (PlannerEnabled, PreferenceRevision) = (preference.Value, preference.Revision);
        Tasks = [];
        if (Available && PlannerEnabled)
        {
            if (AllowedWidgets.Intersect(Default.Widgets).Any()) await LoadCards();
            foreach (var widget in Current.Widgets.Where(w => Widgets.Contains(w.Id)))
                Custom[widget.Id] = await widget.Render();
        }
        var accent = ValidAccent(Palette, Dark) && Hex(Palette) ? Palette :
            Palette == "teal" ? (Dark ? "#5eead4" : "#0f766e") : (Dark ? "#a5b4fc" : "#4338ca");
        ThemeStyle = $"display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,{Math.Clamp(Width,260,420)}px),1fr));" +
            $"gap:{(Density == "compact" ? 4 : 16)}px;font-family:{(Font == "serif" ? "serif" : "system-ui")};" +
            $"border-top:4px solid {accent};background:{(Dark ? "#000" : "#fff")};color:{accent};color-scheme:{(Dark ? "dark" : "light")}";
    }

    public async Task SaveLayout()
    {
        if (!Available || !(await PlannerPreference.Read()).Value) throw new AuthorizationException();
        if (!ValidAccent(Palette, Dark)) { Message = "Choose a hex color with contrast of at least 4.5 to 1."; return; }
        var layout = new Layout(Widgets, Palette, Font, Density, Width, Dark);
        if (!ValidLayout(layout)) { Message = "Choose valid dashboard settings."; return; }
        await Layouts.Set(layout, LayoutRevision);
        await LoadLayout();
    }
    public async Task ResetLayout()
    {
        if (!Available || !(await PlannerPreference.Read()).Value) throw new AuthorizationException();
        await DB.Transaction(async () => { await Layouts.Reset(LayoutRevision); await Sizes.Reset(SizeRevision); });
        await LoadLayout();
    }
    public async Task Promote(string widget)
    {
        await RequirePlanner(widget);
        Widgets = [widget, .. Widgets.Where(w => w != widget)];
        await SaveLayout();
    }
    async Task Edit(Func<Card[], (Card Card, int Index)> change)
    {
        try
        {
            await RequirePlanner();
            var current = await Cards.All();
            var (edit, index) = change(current);
            await Cards.Save(Planner.Change(current, edit, index), CardRevision);
            Title = "";
        }
        catch (Exception e) when (e is ArgumentException or StaleSettingException) { Message = e.Message; }
    }
    public Task AddCard() => Edit(items => (new(Guid.NewGuid().ToString("N"), Title, "Planned",
        string.IsNullOrEmpty(Parent) ? null : Parent, Date(Start), Date(End), string.IsNullOrEmpty(After) ? null : After), items.Length));
    static DateOnly Date(string date) => DateOnly.TryParseExact(date, "yyyy-MM-dd", out var value) ? value : throw new ArgumentException("Invalid date.");
    public async Task Move(string id, string lane, int position)
    {
        await RequirePlanner("board");
        if (HasResourceBoard) throw new AuthorizationException();
        await Edit(items =>
        {
            var card = items.SingleOrDefault(c => c.Id == id) ?? throw new AuthorizationException();
            var others = items.Where(c => c.Id != id).ToArray();
            var target = others.Where(c => c.Lane == lane).ElementAtOrDefault(position);
            return (card with { Lane = lane }, target == null ? others.Length : Array.IndexOf(others, target));
        });
    }
    public int ShiftDays { get; set; }
    public async Task Reparent(string id)
    {
        await RequirePlanner("tree");
        await Edit(items =>
        {
            var card = items.SingleOrDefault(c => c.Id == id) ?? throw new AuthorizationException();
            return (card with { Parent = string.IsNullOrEmpty(Parent) ? null : Parent }, items.Length);
        });
    }

    public async Task Shift(string id)
    {
        await RequirePlanner("schedule");
        await Edit(items =>
        {
            if (ShiftDays is < -365 or > 365) throw new ArgumentException("Move at most one year at a time.");
            var card = items.SingleOrDefault(c => c.Id == id) ?? throw new ArgumentException("Unknown card.");
            return (card with { Start = card.Start.AddDays(ShiftDays), End = card.End.AddDays(ShiftDays) }, Array.IndexOf(items, card));
        });
    }
    public async Task Reschedule(string id)
    {
        await RequirePlanner("schedule");
        await Edit(items =>
            (ApplyDates(items.SingleOrDefault(c => c.Id == id) ?? throw new ArgumentException("Unknown card.")),
            Array.FindIndex(items, c => c.Id == id)));
    }
}
