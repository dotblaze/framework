using System.Linq.Expressions;
using DotBlaze.Support;
using DotBlaze.Tables.Columns;
using DotBlaze.Tables.Columns.Layout;
using DotBlaze.Tables.Filters;
using DotBlaze.Tables.Grouping;
using TableAction = DotBlaze.Actions.Action;

namespace DotBlaze.Tables;

/// <summary>Where the filter form is shown.</summary>
public enum FiltersLayout { Dropdown, AboveContent, AboveContentCollapsible, BelowContent, BeforeContent, AfterContent, Modal }

/// <summary>The interactive state of a table: search, sort, page, page size, filters, column searches and grouping.</summary>
public sealed record TableState
{
    public static readonly IReadOnlyDictionary<string, string> Empty = new Dictionary<string, string>();
    public string Search { get; init; } = "";
    public string Sort { get; init; } = "";
    public bool Descending { get; init; }
    public int Page { get; init; } = 1;
    /// <summary>"" for the default page size, a number, or "all".</summary>
    public string PerPage { get; init; } = "";
    public IReadOnlyDictionary<string, string> Filters { get; init; } = Empty;
    public IReadOnlyDictionary<string, string> ColumnSearches { get; init; } = Empty;
    /// <summary>"" for the default group, "-" for no grouping, else a group attribute.</summary>
    public string Group { get; init; } = "";
    public bool GroupDescending { get; init; }
}

public sealed partial class Table<T> : ITable where T : Model<T>, new()
{
    public bool HasCustomRecords => RecordSource is not null;
    /// <summary>The leaf columns (layouts flattened).</summary>
    public IReadOnlyList<Column> ColumnDefinitions { get; private set; } = [];
    /// <summary>The columns as declared, including Split/Stack/Panel layouts.</summary>
    public IReadOnlyList<Column> ColumnLayout { get; private set; } = [];
    public bool HasContentLayout => ColumnLayout.Any(c => c is LayoutComponent);
    public IReadOnlyList<BaseFilter> FilterDefinitions { get; private set; } = [];
    public IReadOnlyList<TableAction> RecordActionDefinitions { get; private set; } = [];
    public IReadOnlyList<TableAction> ToolbarActionDefinitions { get; private set; } = [];
    public IReadOnlyList<TableAction> EmptyStateActionDefinitions { get; private set; } = [];
    public int PageSize { get; private set; } = 15;
    public bool IsPaginated { get; private set; } = true;
    /// <summary>Page sizes users can choose; 0 means all records.</summary>
    public IReadOnlyList<int> PageOptions { get; private set; } = [];
    public string DefaultSortColumn { get; private set; } = "";
    public bool DefaultDescending { get; private set; }
    public Func<Query<T>, Query<T>>? QueryModifier { get; private set; }
    public Func<TableState, IEnumerable<T>>? RecordSource { get; private set; }
    public IReadOnlyList<Group> GroupDefinitions { get; private set; } = [];
    public string? DefaultGroupName { get; private set; }
    public bool IsGroupingSettingsHidden { get; private set; }
    public string? HeadingText { get; private set; }
    public string? DescriptionText { get; private set; }
    public string? EmptyStateHeadingText { get; private set; }
    public string? EmptyStateDescriptionText { get; private set; }
    public string EmptyStateIconName { get; private set; } = "heroicon-o-x-mark";
    public bool IsStriped { get; private set; }
    public string? PollInterval { get; private set; }
    public Func<object, string?>? RecordUrlResolver { get; private set; }
    public Func<object, string?>? RecordClassesResolver { get; private set; }
    public DotBlaze.Tables.FiltersLayout FiltersLayoutValue { get; private set; } = DotBlaze.Tables.FiltersLayout.Dropdown;
    public int FiltersFormColumnCount { get; private set; } = 1;
    public bool AreFiltersDeferred { get; private set; }
    public string? SearchPlaceholderText { get; private set; }
    public bool? IsSearchableOverride { get; private set; }
    /// <summary>Content grid columns per breakpoint ("default", "sm", "md", "lg", "xl", "2xl").</summary>
    public IReadOnlyDictionary<string, int> ContentGridColumns { get; private set; } = new Dictionary<string, int>();
    public bool IsColumnManagerHidden { get; private set; }

    public static Table<T> Make() => new();
    /// <summary>The columns, or Split/Stack/Panel layouts of columns.</summary>
    public Table<T> Columns(params Column[] columns)
    {
        ColumnLayout = columns;
        ColumnDefinitions = columns.SelectMany(c => c is LayoutComponent layout ? layout.Leaves() : [c]).ToArray();
        if (ColumnDefinitions.Select(c => c.Name).Distinct().Count() != ColumnDefinitions.Count) throw new ArgumentException("Column names must be unique.", nameof(columns));
        return this;
    }
    public Table<T> Filters(params BaseFilter[] filters)
    {
        if (filters.SelectMany(f => f.StateKeys).Distinct().Count() != filters.Sum(f => f.StateKeys.Count)) throw new ArgumentException("Filter names and filter field names must be unique.", nameof(filters));
        FilterDefinitions = filters; return this;
    }
    public Table<T> Filters(BaseFilter[] filters, DotBlaze.Tables.FiltersLayout layout) { FiltersLayoutValue = layout; return Filters(filters); }
    public Table<T> FiltersLayout(DotBlaze.Tables.FiltersLayout layout) { FiltersLayoutValue = layout; return this; }
    public Table<T> FiltersFormColumns(int columns) { FiltersFormColumnCount = Math.Clamp(columns, 1, 6); return this; }
    /// <summary>Filter changes apply only when users press "Apply filters".</summary>
    public Table<T> DeferFilters(bool deferred = true) { AreFiltersDeferred = deferred; return this; }
    public Table<T> RecordActions(params TableAction[] actions) { RecordActionDefinitions = actions; return this; }
    public Table<T> ToolbarActions(params TableAction[] actions) { ToolbarActionDefinitions = actions; return this; }
    public Table<T> ToolbarActions(Actions.BulkActionGroup group) => ToolbarActions(group.Actions.ToArray());
    public Table<T> Paginated(int perPage = 15) { if (perPage is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(perPage)); PageSize = perPage; IsPaginated = true; pageSizeChosen = true; return this; }
    bool pageSizeChosen;
    /// <summary>Paginated(false) shows all records on one page.</summary>
    public Table<T> Paginated(bool paginated) { IsPaginated = paginated; return this; }
    /// <summary>The page sizes users can choose from; 0 (or <see cref="AllRecords"/>) means all records.</summary>
    public Table<T> PaginationPageOptions(params int[] options)
    {
        if (options.Any(o => o is < 0 or > 500)) throw new ArgumentOutOfRangeException(nameof(options));
        PageOptions = options.Distinct().ToArray();
        // Without an explicit Paginated(n), the first option is the default page size.
        if (!pageSizeChosen && PageOptions.FirstOrDefault(o => o > 0) is > 0 and <= 100 and var first) PageSize = first;
        return this;
    }
    public const int AllRecords = 0;
    public Table<T> DefaultPaginationPageOption(int perPage) => perPage == AllRecords ? Paginated(false) : Paginated(perPage);
    /// <summary>Customizes the table's base query (eager loading, extra constraints, joins…) before search, filters and sorting.</summary>
    public Table<T> ModifyQueryUsing(Func<Query<T>, Query<T>> modify) { QueryModifier = modify; return this; }
    /// <summary>A table of records that do not come from a database query; search, sort and pagination run in memory.</summary>
    public Table<T> Records(Func<IEnumerable<T>> records) { RecordSource = _ => records(); return this; }
    /// <summary>Custom data that reads the table state (search, sort, filters) itself.</summary>
    public Table<T> Records(Func<TableState, IEnumerable<T>> records) { RecordSource = records; return this; }
    public Table<T> DefaultSort(string column, string direction = "asc")
    {
        if (direction is not ("asc" or "desc")) throw new ArgumentException("Invalid sort direction.");
        DefaultSortColumn = column; DefaultDescending = direction == "desc"; return this;
    }
    public Table<T> Groups(params Group[] groups) { GroupDefinitions = groups; return this; }
    public Table<T> Groups(params string[] attributes) => Groups(attributes.Select(Group.Make).ToArray());
    public Table<T> DefaultGroup(string attribute)
    {
        if (GroupDefinitions.All(g => g.Attribute != attribute)) GroupDefinitions = [.. GroupDefinitions, Group.Make(attribute)];
        DefaultGroupName = attribute; return this;
    }
    public Table<T> DefaultGroup(Group group) { if (!GroupDefinitions.Contains(group)) GroupDefinitions = [.. GroupDefinitions, group]; DefaultGroupName = group.Attribute; return this; }
    /// <summary>Hides the group dropdown (the default group still applies).</summary>
    public Table<T> GroupingSettingsHidden(bool hidden = true) { IsGroupingSettingsHidden = hidden; return this; }
    public Table<T> Heading(string heading) { HeadingText = heading; return this; }
    public Table<T> Description(string description) { DescriptionText = description; return this; }
    public Table<T> EmptyStateHeading(string heading) { EmptyStateHeadingText = heading; return this; }
    public Table<T> EmptyStateDescription(string description) { EmptyStateDescriptionText = description; return this; }
    public Table<T> EmptyStateIcon(string icon) { EmptyStateIconName = icon; return this; }
    /// <summary>Buttons in the empty state: create actions link to the create page; custom actions run their handler with no record.</summary>
    public Table<T> EmptyStateActions(params TableAction[] actions) { EmptyStateActionDefinitions = actions; return this; }
    public Table<T> Striped(bool striped = true) { IsStriped = striped; return this; }
    /// <summary>Refreshes the table every interval ("10s", "500ms").</summary>
    public Table<T> Poll(string interval = "10s")
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(interval, @"^\d{1,6}(ms|s)$")) throw new ArgumentException("Use an interval such as 10s or 500ms.", nameof(interval));
        PollInterval = interval; return this;
    }
    /// <summary>Makes rows clickable, opening the URL for the record.</summary>
    public Table<T> RecordUrl(Func<T, string?> url) { RecordUrlResolver = record => url((T)record); return this; }
    /// <summary>Extra CSS classes for a row.</summary>
    public Table<T> RecordClasses(Func<T, string?> classes) { RecordClassesResolver = record => classes((T)record); return this; }
    public Table<T> SearchPlaceholder(string placeholder) { SearchPlaceholderText = placeholder; return this; }
    /// <summary>Shows (or hides) the search box regardless of searchable columns.</summary>
    public Table<T> Searchable(bool searchable = true) { IsSearchableOverride = searchable; return this; }
    public Table<T> ColumnManager(bool shown = true) { IsColumnManagerHidden = !shown; return this; }
    /// <summary>Shows records as a grid of cards (use with Split/Stack layouts): ContentGrid(md: 2, xl: 3).</summary>
    public Table<T> ContentGrid(int @default = 1, int sm = 0, int md = 0, int lg = 0, int xl = 0, int xxl = 0)
    {
        var grid = new Dictionary<string, int> { ["default"] = Math.Clamp(@default, 1, 6) };
        foreach (var (name, value) in new[] { ("sm", sm), ("md", md), ("lg", lg), ("xl", xl), ("2xl", xxl) }) if (value > 0) grid[name] = Math.Clamp(value, 1, 6);
        ContentGridColumns = grid; return this;
    }

    public bool IsSearchable => IsSearchableOverride ?? ColumnDefinitions.Any(c => c.IsSearchable && c.IsGloballySearchable);
    public Group? ActiveGroup(TableState state) => state.Group == "-" ? null
        : state.Group.Length > 0 ? GroupDefinitions.SingleOrDefault(g => g.Attribute == state.Group) ?? throw new ArgumentException("Invalid table group.")
        : DefaultGroupName is null ? null : GroupDefinitions.Single(g => g.Attribute == DefaultGroupName);
    /// <summary>The page size for the state: a number, or 0 for all records.</summary>
    public int PerPage(TableState state)
    {
        if (state.PerPage.Length == 0) return IsPaginated ? PageSize : AllRecords;
        var options = PageOptionsOrDefault();
        var value = state.PerPage == "all" ? AllRecords : int.TryParse(state.PerPage, out var n) ? n : -1;
        return options.Contains(value) ? value : throw new ArgumentException("Invalid page size.");
    }
    public IReadOnlyList<int> PageOptionsOrDefault()
    {
        var options = PageOptions.Count > 0 ? PageOptions.ToList() : [5, 10, 25, 50, AllRecords];
        if (IsPaginated && !options.Contains(PageSize)) options.Insert(options.FindIndex(o => o == AllRecords || o > PageSize) is var i and >= 0 ? i : options.Count, PageSize);
        return options;
    }

    public Query<T> Apply(Query<T> query, string search, string sort, bool descending, IReadOnlyDictionary<string, string> filters) =>
        Apply(query, new TableState { Search = search, Sort = sort, Descending = descending, Filters = filters });

    void ValidateState(TableState state)
    {
        if (state.Filters.Keys.Any(key => !FilterDefinitions.Any(f => f.StateKeys.Contains(key)))) throw new ArgumentException("Invalid table filter.");
        foreach (var filter in FilterDefinitions) if (filter.Validate(state.Filters) is { } error) throw new ArgumentException(error);
        foreach (var (name, term) in state.ColumnSearches)
            if (term.Length > 200 || term.Length > 0 && !ColumnDefinitions.Any(c => c.Name == name && c.IsIndividuallySearchable)) throw new ArgumentException("Invalid column search.");
        if (state.Sort.Length > 0 && !ColumnDefinitions.Any(c => c.Name == state.Sort && c.CanSort)) throw new ArgumentException("Invalid sort column.");
        if (state.Search.Length > 200) throw new ArgumentException("Invalid search.");
        ActiveGroup(state);
    }

    /// <summary>
    /// Applies the query modifier, filters, the search box, column searches, the group order and the sort to a query.
    /// keyName (the model key) lets custom search queries combine with the other searchable columns ("or").
    /// </summary>
    public Query<T> Apply(Query<T> query, TableState state, string? keyName = null) =>
        ApplyWithKeys(query, state, keyName == null ? [] : [keyName]);

    public Query<T> ApplyWithKeys(Query<T> query, TableState state, IReadOnlyList<string> keyNames)
    {
        if (QueryModifier is not null) query = QueryModifier(query);
        ValidateState(state);
        foreach (var filter in FilterDefinitions)
            if (filter.IsActive(state.Filters)) query = filter.Apply(query, state.Filters);
        var search = state.Search.Trim();
        var searchable = ColumnDefinitions.Where(c => c.IsSearchable && c.IsGloballySearchable).ToArray();
        if (search.Length > 0 && searchable.Length > 0)
        {
            var parameter = Expression.Parameter(typeof(T), "record");
            Expression? predicate = null;
            foreach (var column in searchable)
            {
                Expression? match = null;
                if (column.SearchQuery is not null)
                {
                    if (keyNames.Count == 0) { query = CustomSearch(query, column, search); continue; }
                    var keys = CustomSearch(Model<T>.Query(), column, search).AsQueryable();
                    var keyParameter = Expression.Parameter(typeof(T), "match");
                    var equal = keyNames.Select(name => (Expression)Expression.Equal(PropertyPath.Access(keyParameter, name),
                        PropertyPath.Access(parameter, name))).Aggregate(Expression.AndAlso);
                    match = Expression.Call(typeof(Queryable), nameof(Queryable.Any), [typeof(T)], keys.Expression,
                        Expression.Lambda(equal, keyParameter));
                }
                else if (column.IsQueryable) match = Contains(parameter, column.Name, search);
                if (match is not null) predicate = predicate is null ? match : Expression.OrElse(predicate, match);
            }
            if (predicate is not null) query = query.Where(Expression.Lambda<Func<T, bool>>(predicate, parameter));
        }
        foreach (var (name, term) in state.ColumnSearches.Where(s => s.Value.Trim().Length > 0))
        {
            var column = ColumnDefinitions.Single(c => c.Name == name);
            if (column.SearchQuery is not null) query = CustomSearch(query, column, term.Trim());
            else if (column.IsQueryable)
            {
                var parameter = Expression.Parameter(typeof(T), "record");
                query = query.Where(Expression.Lambda<Func<T, bool>>(Contains(parameter, column.Name, term.Trim()), parameter));
            }
        }
        var ordered = false;
        if (ActiveGroup(state) is { } group) { query = Order(query, group.Attribute, state.GroupDescending); ordered = true; }
        var (sort, descending) = state.Sort.Length > 0 ? (state.Sort, state.Descending) : (DefaultSortColumn, DefaultDescending);
        if (sort.Length == 0) return query;
        var sortColumn = ColumnDefinitions.SingleOrDefault(c => c.Name == sort && c.CanSort) ?? throw new ArgumentException("Invalid sort column.");
        if (sortColumn.SortQuery is not null)
            return sortColumn.SortQuery is Func<Query<T>, bool, Query<T>> custom ? custom(query, descending) : throw new InvalidOperationException($"The sort query of column '{sort}' is not for {typeof(T).Name}.");
        return Order(query, sort, descending, ordered);
    }
    public bool IsOrdered(TableState state) => ActiveGroup(state) is not null || state.Sort.Length > 0 || DefaultSortColumn.Length > 0;

    static Query<T> CustomSearch(Query<T> query, Column column, string term) => column.SearchQuery is Func<Query<T>, string, Query<T>> custom
        ? custom(query, term) : throw new InvalidOperationException($"The search query of column '{column.Name}' is not for {typeof(T).Name}.");

    static Expression Contains(ParameterExpression parameter, string path, string term)
    {
        var member = PropertyPath.Access(parameter, path);
        if (member.Type != typeof(string)) throw new InvalidOperationException("Searchable columns must be strings; use a custom search query for other types.");
        return Expression.AndAlso(Expression.NotEqual(member, Expression.Constant(null, typeof(string))),
            Expression.Call(member, nameof(string.Contains), Type.EmptyTypes, Expression.Constant(term)));
    }

    /// <summary>Filters, searches, groups and sorts custom (in-memory) records.</summary>
    public IReadOnlyList<T> ApplyToRecords(TableState state)
    {
        if (RecordSource is null) throw new InvalidOperationException("The table has no custom records.");
        ValidateState(state);
        IEnumerable<T> records = RecordSource(state).ToList();
        foreach (var filter in FilterDefinitions)
            if (filter.IsActive(state.Filters)) records = filter.Apply(records, state.Filters);
        var search = state.Search.Trim();
        var searchable = ColumnDefinitions.Where(c => c.IsSearchable && c.IsGloballySearchable).ToArray();
        if (search.Length > 0 && searchable.Length > 0)
            records = records.Where(r => searchable.Any(c => c.Display(r!).Contains(search, StringComparison.OrdinalIgnoreCase)));
        foreach (var (name, term) in state.ColumnSearches.Where(s => s.Value.Trim().Length > 0))
        {
            var column = ColumnDefinitions.Single(c => c.Name == name);
            records = records.Where(r => column.Display(r!).Contains(term.Trim(), StringComparison.OrdinalIgnoreCase));
        }
        var comparer = Comparer<object?>.Create(CompareStates);
        IOrderedEnumerable<T>? ordered = null;
        if (ActiveGroup(state) is { } group)
            ordered = state.GroupDescending ? records.OrderByDescending(r => group.Key(r!), comparer) : records.OrderBy(r => group.Key(r!), comparer);
        var (sort, descending) = state.Sort.Length > 0 ? (state.Sort, state.Descending) : (DefaultSortColumn, DefaultDescending);
        if (sort.Length > 0)
        {
            var column = ColumnDefinitions.SingleOrDefault(c => c.Name == sort && c.IsSortable) ?? throw new ArgumentException("Invalid sort column.");
            ordered = ordered is null
                ? descending ? records.OrderByDescending(r => column.State(r!), comparer) : records.OrderBy(r => column.State(r!), comparer)
                : descending ? ordered.ThenByDescending(r => column.State(r!), comparer) : ordered.ThenBy(r => column.State(r!), comparer);
        }
        return (ordered ?? records).ToList();
    }

    static int CompareStates(object? a, object? b)
    {
        if (a is null) return b is null ? 0 : -1;
        if (b is null) return 1;
        if (a is string x && b is string y) return string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
        if (a.GetType() == b.GetType() && a is IComparable comparable) return comparable.CompareTo(b);
        if (Formatting.TryNumber(a, out var m) && Formatting.TryNumber(b, out var n)) return m.CompareTo(n);
        return string.Compare(PropertyPath.Format(a), PropertyPath.Format(b), StringComparison.OrdinalIgnoreCase);
    }

    public static Query<T> Order(Query<T> query, string path, bool descending, bool then = false)
    {
        var parameter = Expression.Parameter(typeof(T), "record");
        var member = PropertyPath.Access(parameter, path);
        var lambda = Expression.Lambda(typeof(Func<,>).MakeGenericType(typeof(T), member.Type), member, parameter);
        var method = (then ? "ThenBy" : "OrderBy") + (descending ? "Desc" : "");
        return (Query<T>)typeof(Query<T>).GetMethod(method)!.MakeGenericMethod(member.Type).Invoke(query, [lambda])!;
    }
}
