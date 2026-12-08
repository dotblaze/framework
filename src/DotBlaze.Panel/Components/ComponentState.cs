namespace DotBlaze.Components;

/// <summary>Serializable component state. Declarations and callbacks stay on the server.</summary>
public sealed class ComponentState
{
    public Dictionary<string, Dictionary<string, string>> Forms { get; set; } = [];
    public Dictionary<string, List<Dictionary<string, string>>> Items { get; set; } = [];
    [Locked] public Dictionary<string, Dictionary<string, string>> Original { get; set; } = [];
    public Dictionary<string, Dictionary<string, LiveFile?>> Uploads { get; set; } = [];
    public Dictionary<string, Dictionary<string, List<LiveFile>>> MultipleUploads { get; set; } = [];
    public Dictionary<string, ComponentTableState> Tables { get; set; } = [];
    [Locked] public string? Action { get; set; }
    [Locked] public string? ActionTable { get; set; }
    [Locked] public string? ActionRecord { get; set; }
    [Locked] public List<string> LoadedWidgets { get; set; } = [];
    public Dictionary<string, string> WidgetFilters { get; set; } = [];
}

public sealed class ComponentTableState
{
    public string Search { get; set; } = "";
    public string Sort { get; set; } = "";
    public bool Descending { get; set; }
    public int Page { get; set; } = 1;
    public string PerPage { get; set; } = "";
    public Dictionary<string, string> Filters { get; set; } = [];
    public List<string> Selected { get; set; } = [];
    public Dictionary<string, string> AppliedFilters { get; set; } = [];
    public Dictionary<string, List<string>> FilterLists { get; set; } = [];
    public Dictionary<string, List<Dictionary<string, string>>> QueryRules { get; set; } = [];
    public Dictionary<string, string> ColumnSearches { get; set; } = [];
    public List<string> Toggled { get; set; } = [];
    public string Group { get; set; } = "";
    public bool GroupDescending { get; set; }

    public Tables.TableState QueryState(bool deferred = false) => new() { Search = Search, Sort = Sort, Descending = Descending, Page = Page, PerPage = PerPage, Filters = deferred ? AppliedFilters : Filters, ColumnSearches = ColumnSearches, Group = Group, GroupDescending = GroupDescending };
}

/// <summary>Implement explicitly to keep declaration methods out of Live's public action list.</summary>
public interface IHasComponents : ILiveExtensionHost
{
    ComponentState Components { get; set; }
    void DefineComponents(ComponentHost host);
    IEnumerable<ILiveExtension> ILiveExtensionHost.LiveExtensions => [ComponentHost.Extension];
}
