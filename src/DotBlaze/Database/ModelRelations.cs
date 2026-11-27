namespace DotBlaze;

public static partial class Model
{
    public static void MorphMap<T>(string alias) where T : Model<T>, new()
    {
        if (string.IsNullOrWhiteSpace(alias)) throw new ArgumentException("A morph alias cannot be empty.", nameof(alias));
        var types = Facade.Resolve<DatabaseConfig>().MorphTypes;
        if (types.Any(p => p.Key == alias && p.Value != typeof(T) || p.Value == typeof(T) && p.Key != alias))
            throw new InvalidOperationException("Each morph type and alias must be unique.");
        types[alias] = typeof(T);
    }

    internal static string MorphAlias(Type type) => Facade.Resolve<DatabaseConfig>().MorphTypes.FirstOrDefault(p => p.Value == type).Key
        ?? throw new InvalidOperationException($"Register a morph alias for {type.Name} with Model.MorphMap<T>(alias).");

    public static async Task<object?> MorphTo(string? alias, object? id)
    {
        if (alias is null || id is null) return null;
        if (!Facade.Resolve<DatabaseConfig>().MorphTypes.TryGetValue(alias, out var type))
            throw new ArgumentException($"Unknown morph alias '{alias}'.");
        var task = (Task)typeof(Model<>).MakeGenericType(type).GetMethod("Find", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [id])!;
        await task;
        return task.GetType().GetProperty("Result")!.GetValue(task);
    }
}

public abstract partial class Model<T>
{
    public PivotRelation<T, TRelated> ManyToMany<TRelated>(Expression<Func<T, IEnumerable<TRelated>>> navigation) where TRelated : Model<TRelated>, new() =>
        new((T)this, navigation);

    public PivotRelation<T, TRelated> MorphToMany<TRelated>(string table, string parentKey, string relatedKey, string typeColumn) where TRelated : Model<TRelated>, new() =>
        new((T)this, table, parentKey, relatedKey, typeColumn, Model.MorphAlias(typeof(T)));

    public PivotRelation<T, TRelated> MorphedByMany<TRelated>(string table, string parentKey, string relatedKey, string typeColumn) where TRelated : Model<TRelated>, new() =>
        new((T)this, table, parentKey, relatedKey, typeColumn, Model.MorphAlias(typeof(TRelated)));

    public Query<TRelated> MorphMany<TRelated>(Expression<Func<TRelated, string>> type, Expression<Func<TRelated, object?>> id) where TRelated : Model<TRelated>, new()
    {
        RequireSaved();
        var typeName = RelationExpressions.Property(type).Name;
        var idName = RelationExpressions.Property(id).Name;
        var alias = Model.MorphAlias(typeof(T));
        return Model<TRelated>.Where(Query<TRelated>.EqualProperty(typeName, alias))
            .Where(Query<TRelated>.EqualProperty(idName, GetKey()))
            .WithDefaults(new() { [typeName] = alias, [idName] = GetKey() });
    }

    public Query<TRelated> MorphOne<TRelated>(Expression<Func<TRelated, string>> type, Expression<Func<TRelated, object?>> id) where TRelated : Model<TRelated>, new() =>
        MorphMany(type, id).Take(1);

    public Task<object?> MorphTo(string? alias, object? id) => Model.MorphTo(alias, id);

    public T AssociateMorph<TRelated>(Expression<Func<T, string>> type, Expression<Func<T, object?>> id, TRelated related) where TRelated : Model<TRelated>, new()
    {
        if (!related.Exists) throw new InvalidOperationException("Save the related model first.");
        RelationExpressions.Property(type).SetValue(this, Model.MorphAlias(typeof(TRelated)));
        var property = RelationExpressions.Property(id);
        property.SetValue(this, Values.To(related.GetKey(), property.PropertyType));
        return (T)this;
    }

    public Query<TRelated> HasManyThrough<TThrough, TRelated>(Expression<Func<TThrough, object?>> parentForeignKey, Expression<Func<TRelated, object?>> throughForeignKey)
        where TThrough : Model<TThrough>, new() where TRelated : Model<TRelated>, new()
    {
        RequireSaved();
        if (Model<TThrough>.Db.ConnectionName != Db.ConnectionName || Model<TRelated>.Db.ConnectionName != Db.ConnectionName)
            throw new InvalidOperationException("Through relationships need the same database connection.");
        var through = Model<TThrough>.Where(Query<TThrough>.EqualProperty(RelationExpressions.Property(parentForeignKey).Name, GetKey())).AsQueryable();
        var key = Model<TThrough>.Db.Model.FindEntityType(typeof(TThrough))!.FindPrimaryKey()!.Properties.Single().PropertyInfo!;
        var relatedKey = RelationExpressions.Property(throughForeignKey);
        var p = Expression.Parameter(typeof(TThrough), "through");
        var keys = Expression.Call(typeof(Queryable), nameof(Queryable.Select), [typeof(TThrough), relatedKey.PropertyType], through.Expression,
            Expression.Quote(Expression.Lambda(Expression.Convert(Expression.Property(p, key), relatedKey.PropertyType), p)));
        var r = Expression.Parameter(typeof(TRelated), "related");
        var contains = Expression.Call(typeof(Queryable), nameof(Queryable.Contains), [relatedKey.PropertyType], keys, Expression.Property(r, relatedKey));
        return Model<TRelated>.Where(Expression.Lambda<Func<TRelated, bool>>(contains, r));
    }

    public Query<TRelated> HasOneThrough<TThrough, TRelated>(Expression<Func<TThrough, object?>> parentForeignKey, Expression<Func<TRelated, object?>> throughForeignKey)
        where TThrough : Model<TThrough>, new() where TRelated : Model<TRelated>, new() =>
        HasManyThrough(parentForeignKey, throughForeignKey).Take(1);

    internal void RequireSaved()
    {
        if (!Exists) throw new InvalidOperationException($"Save {typeof(T).Name} before using its relationships.");
    }
}

public sealed partial class Query<T>
{
    public Query<T> LatestOfMany() => OfKey(maximum: true);
    public Query<T> OldestOfMany() => OfKey(maximum: false);
    public Query<T> OfMany<TKey>(Expression<Func<T, TKey>> column, bool maximum = true)
    {
        var ordered = maximum ? source.OrderByDescending(column) : source.OrderBy(column);
        return With(OrderByKey(ordered, maximum, then: true).Take(1));
    }
    Query<T> OfKey(bool maximum) => With(OrderByKey(source, maximum).Take(1));
    IQueryable<T> OrderByKey(IQueryable<T> query, bool descending, bool then = false)
    {
        var key = db.Model.FindEntityType(typeof(T))!.FindPrimaryKey()!.Properties.Single();
        var p = Expression.Parameter(typeof(T), "m");
        var selector = Expression.Lambda(Expression.Property(p, key.PropertyInfo!), p);
        var method = then ? descending ? nameof(Queryable.ThenByDescending) : nameof(Queryable.ThenBy) :
            descending ? nameof(Queryable.OrderByDescending) : nameof(Queryable.OrderBy);
        return query.Provider.CreateQuery<T>(Expression.Call(typeof(Queryable), method, [typeof(T), key.ClrType], query.Expression, Expression.Quote(selector)));
    }
}

internal static class RelationExpressions
{
    public static PropertyInfo Property(LambdaExpression expression)
    {
        var body = expression.Body is UnaryExpression u ? u.Operand : expression.Body;
        return body is MemberExpression { Member: PropertyInfo property, Expression: ParameterExpression }
            ? property : throw new ArgumentException("Use a direct property expression.");
    }

    public static Expression<Func<T, bool>> Keys<T>(IEnumerable<object?> keys) where T : Model<T>, new()
    {
        var key = Model<T>.Db.Model.FindEntityType(typeof(T))!.FindPrimaryKey()!.Properties.Single();
        var values = keys.Select(k => Values.To(k, key.ClrType)).ToArray();
        var array = Array.CreateInstance(key.ClrType, values.Length);
        for (var i = 0; i < values.Length; i++) array.SetValue(values[i], i);
        var p = Expression.Parameter(typeof(T), "m");
        return Expression.Lambda<Func<T, bool>>(Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [key.ClrType],
            Expression.Constant(array), Expression.Property(p, key.PropertyInfo!)), p);
    }
}
