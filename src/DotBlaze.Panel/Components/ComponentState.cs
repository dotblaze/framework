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
    public Dictionary<string, string> ActionData { get; set; } = [];
    [Locked] public List<string> LoadedWidgets { get; set; } = [];
    [Locked] public Dictionary<string, string> ActionOriginal { get; set; } = [];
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
    public Tables.TableState QueryState() => new() { Search = Search, Sort = Sort, Descending = Descending, Page = Page, PerPage = PerPage, Filters = Filters };
}

/// <summary>Implement explicitly to keep declaration methods out of Live's public action list.</summary>
public interface IHasComponents : ILiveExtensionHost
{
    ComponentState Components { get; set; }
    void DefineComponents(ComponentHost host);
    IEnumerable<ILiveExtension> ILiveExtensionHost.LiveExtensions => [ComponentHost.Extension];
}
