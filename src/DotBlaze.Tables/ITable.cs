using DotBlaze.Tables.Columns;
using DotBlaze.Tables.Filters;
using DotBlaze.Tables.Grouping;
using TableAction = DotBlaze.Actions.Action;

namespace DotBlaze.Tables;

/// <summary>The model-independent settings of a table, for views and other code that does not know the model type.</summary>
public interface ITable
{
    IReadOnlyList<Column> ColumnDefinitions { get; }
    IReadOnlyList<Column> ColumnLayout { get; }
    bool HasContentLayout { get; }
    IReadOnlyList<BaseFilter> FilterDefinitions { get; }
    IReadOnlyList<TableAction> RecordActionDefinitions { get; }
    IReadOnlyList<TableAction> ToolbarActionDefinitions { get; }
    IReadOnlyList<TableAction> EmptyStateActionDefinitions { get; }
    int PageSize { get; }
    bool IsPaginated { get; }
    string DefaultSortColumn { get; }
    bool DefaultDescending { get; }
    IReadOnlyList<Group> GroupDefinitions { get; }
    string? DefaultGroupName { get; }
    bool IsGroupingSettingsHidden { get; }
    string? HeadingText { get; }
    string? DescriptionText { get; }
    string? EmptyStateHeadingText { get; }
    string? EmptyStateDescriptionText { get; }
    string EmptyStateIconName { get; }
    bool IsStriped { get; }
    string? PollInterval { get; }
    Func<object, string?>? RecordUrlResolver { get; }
    Func<object, string?>? RecordClassesResolver { get; }
    FiltersLayout FiltersLayoutValue { get; }
    int FiltersFormColumnCount { get; }
    bool AreFiltersDeferred { get; }
    string? SearchPlaceholderText { get; }
    bool IsSearchable { get; }
    IReadOnlyDictionary<string, int> ContentGridColumns { get; }
    bool IsColumnManagerHidden { get; }
    bool HasCustomRecords { get; }
    IReadOnlyList<int> PageOptionsOrDefault();
}
