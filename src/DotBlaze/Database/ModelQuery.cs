using System.Collections;
using Microsoft.EntityFrameworkCore.Metadata;

namespace DotBlaze;

public sealed partial class Query<T>
{
    Dictionary<string, object?> defaults = [];
    internal Query<T> WithDefaults(Dictionary<string, object?> values)
    {
        var query = With(source);
        query.defaults = new(values);
        return query;
    }
    T New(object attributes)
    {
        var model = new T().Fill(attributes);
        foreach (var (name, value) in defaults)
        {
            var prop = typeof(T).GetProperty(name)!;
            prop.SetValue(model, Values.To(value, prop.PropertyType));
        }
        return model;
    }
    public async Task<T> Create(object attributes)
    {
        var model = New(attributes);
        await model.Save();
        return model;
    }

    public async Task<T> FirstOrNew(object attributes, object? values = null)
    {
        var found = await Matching(attributes).First();
        return found ?? New(Merge(attributes, values));
    }

    public async Task<T> FirstOrCreate(object attributes, object? values = null) => (await FindOrCreate(attributes, values)).Model;

    async Task<(T Model, bool Created)> FindOrCreate(object attributes, object? values)
    {
        var query = Matching(attributes);
        if (await query.First() is { } found) return (found, false);
        var model = New(Merge(attributes, values));
        try { await model.Save(); return (model, true); }
        catch (DbUpdateException)
        {
            db.Entry(model).State = EntityState.Detached;
            // Only a competing insert of the matching row is recoverable.
            if (await query.First() is { } winner) return (winner, false);
            throw;
        }
    }

    public async Task<T> UpdateOrCreate(object attributes, object? values = null)
    {
        var (model, created) = await FindOrCreate(attributes, values);
        if (!created) await model.Update(values ?? new { });
        return model;
    }

    Query<T> Matching(object attributes)
    {
        var query = this;
        foreach (var (name, value) in Naming.ToDictionary(attributes))
            query = query.Where(EqualProperty(name, value));
        return query;
    }

    internal static Expression<Func<T, bool>> EqualProperty(string name, object? value)
    {
        var prop = typeof(T).GetProperties().FirstOrDefault(p => Naming.Normalize(p.Name) == Naming.Normalize(name) && p.GetIndexParameters().Length == 0)
            ?? throw new ArgumentException($"{typeof(T).Name} has no property '{name}'.");
        var p = Expression.Parameter(typeof(T), "m");
        var box = Expression.Convert(Expression.Property(Expression.Constant(new Box(Values.To(value, prop.PropertyType))), nameof(Box.Value)), prop.PropertyType);
        return Expression.Lambda<Func<T, bool>>(Expression.Equal(Expression.Property(p, prop), box), p);
    }

    static Dictionary<string, object?> Merge(object attributes, object? values)
    {
        var result = Naming.ToDictionary(attributes);
        foreach (var (key, value) in Naming.ToDictionary(values)) result[key] = value;
        return result;
    }

    public async Task<bool> Chunk(int count, Func<Collection<T>, Task<bool>> callback)
    {
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count));
        var query = AsNoTracking().With(OrderedForPaging());
        for (var offset = 0; ; offset += count)
        {
            var items = await query.Skip(offset).Take(count).Get();
            if (items.Count == 0) return true;
            var more = await callback(items);
            DetachSaved(items);
            if (!more) return false;
            if (items.Count < count) return true;
        }
    }

    public async Task<bool> ChunkById(int count, Func<Collection<T>, Task<bool>> callback)
    {
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count));
        var key = db.Model.FindEntityType(typeof(T))!.FindPrimaryKey()!.Properties.Single();
        var parameter = Expression.Parameter(typeof(T), "m");
        var member = Expression.Property(parameter, key.PropertyInfo!);
        var order = Expression.Lambda(member, parameter);
        object? last = null;
        while (true)
        {
            var next = source;
            if (last is not null)
            {
                Expression left = member, right = Expression.Convert(Expression.Property(Expression.Constant(new Box(last)), nameof(Box.Value)), key.ClrType);
                if (key.ClrType == typeof(string))
                {
                    left = Expression.Call(typeof(string).GetMethod(nameof(string.Compare), [typeof(string), typeof(string)])!, left, right);
                    right = Expression.Constant(0);
                }
                next = next.Where(Expression.Lambda<Func<T, bool>>(Expression.GreaterThan(left, right), parameter));
            }
            next = next.Provider.CreateQuery<T>(Expression.Call(typeof(Queryable), nameof(Queryable.OrderBy), [typeof(T), key.ClrType], next.Expression, Expression.Quote(order)));
            var items = await With(next.AsNoTracking().Take(count)).Get();
            if (items.Count == 0) return true;
            last = key.PropertyInfo!.GetValue(items.Last());
            var more = await callback(items);
            DetachSaved(items);
            if (!more) return false;
            if (items.Count < count) return true;
        }
    }

    public async IAsyncEnumerable<T> Cursor()
    {
        if (aggregates.Count == 0)
        {
            await foreach (var model in Locked(source.AsNoTracking()).AsAsyncEnumerable()) yield return model;
        }
        else await foreach (var row in ProjectAggregates(Locked(source.AsNoTracking())).AsAsyncEnumerable()) yield return AggregateModel(row);
    }

    public async IAsyncEnumerable<T> Lazy(int count = 1000)
    {
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count));
        for (var offset = 0; ; offset += count)
        {
            var items = await With(OrderedForPaging().AsNoTracking()).Skip(offset).Take(count).Get();
            foreach (var item in items) yield return item;
            if (items.Count < count) yield break;
        }
    }

    IQueryable<T> OrderedForPaging()
    {
        for (Expression node = source.Expression; node is MethodCallExpression call; node = call.Arguments[0])
            if (call.Method.DeclaringType == typeof(Queryable) && call.Method.Name is nameof(Queryable.OrderBy) or nameof(Queryable.OrderByDescending))
                return source;
        return OrderByKey(source, descending: false);
    }

    void DetachSaved(IEnumerable<T> models)
    {
        foreach (var model in models)
            if (db.Entry(model).State == EntityState.Unchanged) db.Entry(model).State = EntityState.Detached;
    }

    /// <summary>Atomic database upsert; ignores query predicates/scopes, events, and mass-assignment rules.</summary>
    public async Task<int> Upsert(object values, string[] uniqueBy, string[]? update = null)
    {
        if (uniqueBy.Length == 0) throw new ArgumentException("Upsert needs a unique key.", nameof(uniqueBy));
        var entity = db.Model.FindEntityType(typeof(T))!;
        var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
        var properties = entity.GetProperties().Where(p => p.PropertyInfo is not null).ToList();
        IProperty Property(string name) => properties.FirstOrDefault(p => Naming.Normalize(p.Name) == Naming.Normalize(name))
            ?? throw new ArgumentException($"{typeof(T).Name} has no mapped property '{name}'.");
        var rows = values is IEnumerable many && values is not string && values is not IDictionary
            ? many.Cast<object>().ToArray() : [values];
        if (rows.Length == 0) return 0;
        var now = Date.UtcNow.UtcDateTime;
        var data = rows.Select(row =>
        {
            var input = Naming.ToDictionary(row);
            foreach (var name in new[] { "CreatedAt", "UpdatedAt" })
                if (properties.Any(p => p.Name == name && (p.ClrType == typeof(DateTime) || p.ClrType == typeof(DateTime?))) &&
                    !input.Keys.Any(k => Naming.Normalize(k) == Naming.Normalize(name))) input[name] = now;
            return input.ToDictionary(kv => Property(kv.Key).GetColumnName(table)!, kv =>
            {
                var property = Property(kv.Key);
                var value = Values.To(kv.Value, property.ClrType);
                return property.GetTypeMapping().Converter?.ConvertToProvider(value) ?? value;
            });
        }).ToArray();
        var keys = uniqueBy.Select(n => Property(n).GetColumnName(table)!).ToArray();
        var columns = update?.Select(n => Property(n).GetColumnName(table)!).ToList()
            ?? data.SelectMany(d => d.Keys).Distinct().Where(n => !keys.Contains(n) && n != properties.FirstOrDefault(p => p.Name == "CreatedAt")?.GetColumnName(table)).ToList();
        if (properties.FirstOrDefault(p => p.Name == "UpdatedAt") is { } updated && !columns.Contains(updated.GetColumnName(table)!))
            columns.Add(updated.GetColumnName(table)!);
        return await Bulk(new DatabaseConnection(db).Table(entity.GetTableName()!).Upsert(data, keys, [.. columns]));
    }
}
