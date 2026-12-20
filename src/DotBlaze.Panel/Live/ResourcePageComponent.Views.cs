using System.Text.Json;
using DotBlaze.Panel.Contracts;
using DotBlaze.Tables;

namespace DotBlaze.Panel.Live;

public sealed partial class ResourcePageComponent
{
    public string ViewName { get; set; } = "";
    [Locked] public long ViewRevision { get; set; }
    public SavedFilterSet? SavedViews { get; private set; }
    public string? ViewMessage { get; private set; }

    ISavedFilters? ViewStore => PanelContext.Current.Panel?.Plugins.OfType<ISavedFilters>().SingleOrDefault();
    FilterOwner Owner()
    {
        var user = Auth.User<IAuthenticatable>() ?? throw new AuthorizationException();
        var id = user.GetAuthIdentifier();
        return new(user.GetType().FullName!, JsonSerializer.Serialize(new { type = id.GetType().Name, id }),
            PanelId, TenantKey, PageKey, JsonSerializer.Serialize(ParentRecords.OrderBy(p => p.Key)));
    }

    async Task ReadViews()
    {
        if (ViewStore is { } store) (SavedViews, ViewRevision) = await store.Read(Owner());
    }

    async Task ApplyDefaultView(ITable table)
    {
        await ReadViews();
        if (SavedViews?.Default is { } name && SavedViews.Views.TryGetValue(name, out var saved))
            Restore(table, name, saved);
    }

    void Restore(ITable table, string name, SavedFilter saved)
    {
        ViewName = name;
        var filters = table.FilterDefinitions.Where(f => !f.IsHidden).ToList();
        var columns = table.ColumnDefinitions.Where(c => !c.IsHidden).ToList();
        if (saved.Version != 1 || saved.Search.Length > 200 ||
            saved.Sort.Length > 0 && !columns.Any(c => c.IsSortable && c.Name == saved.Sort) ||
            saved.Filters.Keys.Any(k => !filters.Any(f => f.StateKeys.Contains(k))) ||
            filters.Any(f => f.Validate(saved.Filters) is not null) ||
            saved.ColumnSearches.Any(s => s.Value.Length > 200 || !columns.Any(c => c.IsIndividuallySearchable && c.Name == s.Key)) ||
            saved.Columns.Any(n => !columns.Any(c => c.IsToggleable && c.Name == n)))
        {
            ViewMessage = "This view has outdated fields. Adjust the table and save it again.";
            return;
        }
        Search = saved.Search;
        Sort = saved.Sort;
        Descending = saved.Descending;
        FilterValues = new(saved.Filters);
        ColumnSearches = new(saved.ColumnSearches);
        ToggledColumns = [.. saved.Columns];
        LoadFilterControls(table);
        PageNumber = 1;
        SelectedRecords.Clear();
    }

    public async Task LoadView(string name)
    {
        var (_, table) = await ListTable();
        await ReadViews();
        if (SavedViews is null || !SavedViews.Views.TryGetValue(name, out var saved)) throw new AuthorizationException();
        Restore(table, name, saved);
    }

    public async Task ChangeView(string operation)
    {
        var (_, table) = await ListTable();
        var store = ViewStore ?? throw new AuthorizationException();
        var owner = Owner();
        var (set, revision) = await store.Read(owner);
        var name = ViewName.Trim();
        if (operation == "reset")
        {
            ViewName = Search = Sort = "";
            Descending = false;
            FilterValues = table.FilterDefinitions.SelectMany(f => f.DefaultState).ToDictionary();
            ColumnSearches.Clear();
            ToggledColumns = table.ColumnDefinitions.Where(c => c.IsToggleable && !c.IsHidden && !c.IsToggledHiddenByDefault).Select(c => c.Name).ToList();
            LoadFilterControls(table);
            PageNumber = 1;
            SelectedRecords.Clear();
            return;
        }
        if (revision != ViewRevision) { ViewMessage = "Views changed. Reload and try again."; return; }
        if (name.Length is < 1 or > 60 || name.Any(char.IsControl)) { ViewMessage = "Enter a view name of 1–60 characters."; return; }
        if (operation == "save")
        {
            await SyncFilters();
            if (set.Views.Count >= 30 && !set.Views.ContainsKey(name)) { ViewMessage = "Remove a view before adding another."; return; }
            var filters = FilterValues.Where(p => table.FilterDefinitions.Any(f => !f.IsHidden && f.StateKeys.Contains(p.Key))).ToDictionary();
            var searches = ColumnSearches.Where(p => table.ColumnDefinitions.Any(c => !c.IsHidden && c.IsIndividuallySearchable && c.Name == p.Key)).ToDictionary();
            var columns = ToggledColumns.Where(n => table.ColumnDefinitions.Any(c => !c.IsHidden && c.IsToggleable && c.Name == n)).Distinct().ToList();
            if (Search.Length > 200 || Sort.Length > 0 && !table.ColumnDefinitions.Any(c => !c.IsHidden && c.IsSortable && c.Name == Sort)
                || searches.Values.Any(v => v.Length > 200) || table.FilterDefinitions.Any(f => f.Validate(filters) != null))
                throw new LiveException("Invalid saved filters.");
            set.Views[name] = new(1, Search, Sort, Descending, filters, searches, columns);
        }
        else if (!set.Views.ContainsKey(name)) { ViewMessage = "Select a saved view first."; return; }
        else if (operation == "default") set = set with { Default = set.Default == name ? null : name };
        else if (operation == "delete")
        {
            set.Views.Remove(name);
            if (set.Default == name) set = set with { Default = null };
            ViewName = "";
        }
        else throw new AuthorizationException();
        ViewMessage = await store.Save(owner, set, revision) ? "Views updated." : "Views changed. Reload and try again.";
    }
}
