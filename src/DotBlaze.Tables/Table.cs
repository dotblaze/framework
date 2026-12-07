using System.Linq.Expressions;
using DotBlaze.Support;
using DotBlaze.Tables.Columns;
using DotBlaze.Tables.Filters;
using TableAction = DotBlaze.Actions.Action;

namespace DotBlaze.Tables;

public sealed partial class Table<T> where T : Model<T>, new()
{
    public IReadOnlyList<Column> ColumnDefinitions { get; private set; } = [];
    public IReadOnlyList<BaseFilter> FilterDefinitions { get; private set; } = [];
    public IReadOnlyList<TableAction> RecordActionDefinitions { get; private set; } = [];
    public IReadOnlyList<TableAction> ToolbarActionDefinitions { get; private set; } = [];
    public int PageSize { get; private set; } = 15;
    public string DefaultSortColumn { get; private set; } = "";
    public bool DefaultDescending { get; private set; }
    public Func<Query<T>, Query<T>>? QueryModifier { get; private set; }
    public static Table<T> Make() => new();
    public Table<T> Columns(params Column[] columns) { ColumnDefinitions = columns; return this; }
    public Table<T> Filters(params BaseFilter[] filters) { FilterDefinitions = filters; return this; }
    public Table<T> RecordActions(params TableAction[] actions) { RecordActionDefinitions = actions; return this; }
    public Table<T> ToolbarActions(params TableAction[] actions) { ToolbarActionDefinitions = actions; return this; }
    public Table<T> ToolbarActions(Actions.BulkActionGroup group) => ToolbarActions(group.Actions.ToArray());
    public Table<T> Paginated(int perPage = 15) { if (perPage is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(perPage)); PageSize = perPage; return this; }
    /// <summary>Customizes the table's base query (eager loading, extra constraints, joins…) before search, filters and sorting.</summary>
    public Table<T> ModifyQueryUsing(Func<Query<T>, Query<T>> modify) { QueryModifier = modify; return this; }
    public Table<T> DefaultSort(string column, string direction = "asc")
    {
        if (direction is not ("asc" or "desc")) throw new ArgumentException("Invalid sort direction.");
        DefaultSortColumn = column; DefaultDescending = direction == "desc"; return this;
    }

    public Query<T> Apply(Query<T> query, string search, string sort, bool descending, IReadOnlyDictionary<string, string> filters)
    {
        if (QueryModifier is not null) query = QueryModifier(query);
        if (filters.Keys.Any(key => !FilterDefinitions.Any(f => f.StateKeys.Contains(key)))) throw new ArgumentException("Invalid table filter.");
        foreach (var filter in FilterDefinitions)
        {
            if (filter.Validate(filters) is { } error) throw new ArgumentException(error);
            if (filter.IsActive(filters)) query = filter.Apply(query, filters);
        }
        if (search.Length > 0 && ColumnDefinitions.Any(c => c.IsSearchable && c.IsQueryable))
        {
            var parameter = Expression.Parameter(typeof(T), "record");
            Expression? predicate = null;
            foreach (var column in ColumnDefinitions.Where(c => c.IsSearchable && c.IsQueryable))
            {
                var member = PropertyPath.Access(parameter, column.Name);
                if (member.Type != typeof(string)) throw new InvalidOperationException("Searchable columns must be strings.");
                var match = Expression.AndAlso(Expression.NotEqual(member, Expression.Constant(null, typeof(string))),
                    Expression.Call(member, nameof(string.Contains), Type.EmptyTypes, Expression.Constant(search)));
                predicate = predicate is null ? match : Expression.OrElse(predicate, match);
            }
            query = query.Where(Expression.Lambda<Func<T, bool>>(predicate!, parameter));
        }
        if (sort.Length == 0) { sort = DefaultSortColumn; descending = DefaultDescending; }
        if (sort.Length == 0) return query;
        if (!ColumnDefinitions.Any(c => c.Name == sort && c.IsSortable && c.IsQueryable)) throw new ArgumentException("Invalid sort column.");
        return Order(query, sort, descending);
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
