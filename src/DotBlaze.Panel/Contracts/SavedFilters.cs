namespace DotBlaze.Panel.Contracts;

public sealed record SavedFilter(int Version, string Search, string Sort, bool Descending,
    Dictionary<string, string> Filters, Dictionary<string, string> ColumnSearches, List<string> Columns);
public sealed record SavedFilterSet(Dictionary<string, SavedFilter> Views, string? Default = null);
public sealed record FilterOwner(string UserType, string UserId, string Panel, string? Tenant, string Resource, string Parent);

public interface ISavedFilters : IPlugin
{
    Task<(SavedFilterSet Set, long Revision)> Read(FilterOwner owner);
    Task<bool> Save(FilterOwner owner, SavedFilterSet set, long revision);
}
