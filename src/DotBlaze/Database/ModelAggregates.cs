namespace DotBlaze;

public sealed partial class Query<T>
{
    Dictionary<string, LambdaExpression> aggregates = [];

    public Query<T> WithCount<TRelated>(Expression<Func<T, IEnumerable<TRelated>>> relation, string? alias = null)
    {
        var count = Expression.Call(typeof(Enumerable), nameof(Enumerable.Count), [typeof(TRelated)], relation.Body);
        return WithAggregate(alias ?? RelationName(relation.Body) + "Count", Expression.Lambda(count, relation.Parameters));
    }

    public Query<T> WithSum<TRelated, TNumber>(Expression<Func<T, IEnumerable<TRelated>>> relation, Expression<Func<TRelated, TNumber>> column, string? alias = null)
    {
        var sum = typeof(Enumerable).GetMethods().SingleOrDefault(m => m.Name == nameof(Enumerable.Sum) && m.IsGenericMethodDefinition &&
            m.GetParameters().Length == 2 && m.ReturnType == typeof(TNumber))
            ?? throw new ArgumentException("WithSum needs an int, long, float, double, or decimal selector (optionally nullable).");
        var body = Expression.Call(sum.MakeGenericMethod(typeof(TRelated)), relation.Body, column);
        return WithAggregate(alias ?? RelationName(relation.Body) + "Sum" + RelationName(column.Body), Expression.Lambda(body, relation.Parameters));
    }

    Query<T> WithAggregate(string name, LambdaExpression expression)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("An aggregate needs a name.");
        if (typeof(T).GetProperties().Any(p => Naming.Normalize(p.Name) == Naming.Normalize(name)))
            throw new ArgumentException($"Aggregate '{name}' collides with a model property. Use another alias.");
        var query = With(source);
        query.aggregates[name] = expression;
        return query;
    }

    static string RelationName(Expression expression) => expression switch
    {
        MemberExpression m => m.Member.Name,
        MethodCallExpression m => RelationName(m.Arguments[0]),
        UnaryExpression u => RelationName(u.Operand),
        _ => throw new ArgumentException("Use a navigation or property expression, or give an explicit alias."),
    };

    sealed class AggregateRow
    {
        public T Model { get; set; } = null!;
        public object?[] Values { get; set; } = [];
    }

    sealed class ReplaceParameter(ParameterExpression from, Expression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }

    IQueryable<AggregateRow> ProjectAggregates(IQueryable<T> query)
    {
        var p = Expression.Parameter(typeof(T), "model");
        var values = aggregates.Values.Select(a => Expression.Convert(new ReplaceParameter(a.Parameters[0], p).Visit(a.Body)!, typeof(object)));
        var projection = Expression.Lambda<Func<T, AggregateRow>>(Expression.MemberInit(Expression.New(typeof(AggregateRow)),
            Expression.Bind(typeof(AggregateRow).GetProperty(nameof(AggregateRow.Model))!, p),
            Expression.Bind(typeof(AggregateRow).GetProperty(nameof(AggregateRow.Values))!, Expression.NewArrayInit(typeof(object), values))), p);
        return query.Select(projection);
    }

    T AggregateModel(AggregateRow row)
    {
        var i = 0;
        foreach (var name in aggregates.Keys) ModelState.Of(row.Model).Extras[name] = row.Values[i++];
        return row.Model;
    }

    async Task<List<T>> Materialize(IQueryable<T> query) => aggregates.Count == 0 ? await Locked(query).ToListAsync() :
        (await ProjectAggregates(Locked(query)).ToListAsync()).Select(AggregateModel).ToList();
}
