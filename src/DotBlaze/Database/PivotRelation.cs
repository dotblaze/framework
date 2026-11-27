using Microsoft.EntityFrameworkCore.Metadata;

namespace DotBlaze;

/// <summary>A normal or polymorphic many-to-many relation. Writes affect only its pivot rows.</summary>
public sealed class PivotRelation<TParent, TRelated> where TParent : Model<TParent>, new() where TRelated : Model<TRelated>, new()
{
    readonly TParent parent;
    readonly DotBlazeDbContext db;
    readonly string table, parentKey, relatedKey;
    readonly string? typeColumn, alias;
    readonly ISkipNavigation? navigation;
    string[] columns = [];
    bool timestamps;

    internal PivotRelation(TParent parent, Expression<Func<TParent, IEnumerable<TRelated>>> expression)
    {
        this.parent = parent;
        db = Model<TParent>.Db;
        navigation = db.Model.FindEntityType(typeof(TParent))!.FindSkipNavigation(RelationExpressions.Property(expression).Name)
            ?? throw new ArgumentException("Use a mapped many-to-many navigation.");
        var join = navigation.JoinEntityType;
        var store = StoreObjectIdentifier.Table(join.GetTableName()!, join.GetSchema());
        table = join.GetTableName()!;
        parentKey = navigation.ForeignKey.Properties.Single().GetColumnName(store)!;
        relatedKey = navigation.Inverse!.ForeignKey.Properties.Single().GetColumnName(store)!;
        timestamps = join.FindProperty("CreatedAt") is not null && join.FindProperty("UpdatedAt") is not null;
        Check();
    }

    internal PivotRelation(TParent parent, string table, string parentKey, string relatedKey, string typeColumn, string alias)
    {
        this.parent = parent;
        db = Model<TParent>.Db;
        (this.table, this.parentKey, this.relatedKey, this.typeColumn, this.alias) = (table, Identifier(parentKey), Identifier(relatedKey), Identifier(typeColumn), alias);
        Check();
    }

    void Check()
    {
        parent.RequireSaved();
        if (Model<TRelated>.Db.ConnectionName != db.ConnectionName) throw new InvalidOperationException("Pivot relationships need the same connection.");
    }

    public PivotRelation<TParent, TRelated> WithPivot(params string[] names)
    {
        var copy = (PivotRelation<TParent, TRelated>)MemberwiseClone();
        copy.columns = names.Select(Column).ToArray();
        return copy;
    }

    public PivotRelation<TParent, TRelated> WithTimestamps()
    {
        var copy = (PivotRelation<TParent, TRelated>)MemberwiseClone();
        copy.timestamps = true;
        return copy;
    }

    TableQuery Rows()
    {
        var query = new DatabaseConnection(db).Table(table).Where(parentKey, parent.GetKey());
        return typeColumn is null ? query : query.Where(typeColumn, alias);
    }

    public async Task<Query<TRelated>> Query()
    {
        var keys = await Rows().Pluck(relatedKey);
        return Model<TRelated>.Where(RelationExpressions.Keys<TRelated>(keys));
    }

    public async Task<Collection<TRelated>> Get(Func<Query<TRelated>, Query<TRelated>>? scope = null)
    {
        var selected = new[] { parentKey, relatedKey }.Concat(typeColumn is null ? [] : new[] { typeColumn }).Concat(columns)
            .Concat(timestamps ? ["created_at", "updated_at"] : []).Distinct().ToArray();
        var rows = await Rows().Select(selected.Cast<object>().ToArray()).Get();
        var query = Model<TRelated>.Where(RelationExpressions.Keys<TRelated>(rows.Select(r => r[relatedKey]))).AsNoTracking();
        var models = await (scope?.Invoke(query) ?? query).Get();
        var keyType = Model<TRelated>.Db.Model.FindEntityType(typeof(TRelated))!.FindPrimaryKey()!.Properties.Single().ClrType;
        var pivots = rows.ToDictionary(row => Values.To(row[relatedKey], keyType)!);
        foreach (var model in models) ModelState.Of(model).Extras["pivot"] = pivots[model.GetKey()!];
        return models;
    }

    public async Task<int> Attach(object id, object? attributes = null)
    {
        EnsureClean();
        await RequireRelated([id]);
        var row = Row(id, attributes);
        var result = await new DatabaseConnection(db).Table(table).Upsert(row, IdentityColumns(), UpdateColumns(row));
        await Reload();
        return result;
    }

    public async Task<int> Detach(object? id = null)
    {
        EnsureClean();
        var query = Rows();
        if (id is not null) query.Where(relatedKey, id);
        var result = await query.Delete();
        await Reload();
        return result;
    }

    public async Task<int> UpdateExistingPivot(object id, object attributes)
    {
        EnsureClean();
        var values = Attributes(attributes);
        if (timestamps) values["updated_at"] = Date.UtcNow.UtcDateTime;
        if (values.Count == 0) return 0;
        var result = await Rows().Where(relatedKey, id).Update(values);
        await Reload();
        return result;
    }

    public async Task<int> Sync<TKey>(IEnumerable<TKey> ids, object? attributes = null)
    {
        EnsureClean();
        var keys = ids.Cast<object>().Distinct().ToArray();
        await RequireRelated(keys);
        var rows = keys.Select(id => Row(id, attributes)).ToArray();
        var count = 0;
        await new DatabaseConnection(db).Transaction(async () =>
        {
            count += await Rows().WhereNotIn(relatedKey, keys).Delete();
            if (rows.Length > 0) count += await new DatabaseConnection(db).Table(table).Upsert(rows, IdentityColumns(), UpdateColumns(rows[0]));
        });
        await Reload();
        return count;
    }

    async Task RequireRelated(object[] ids)
    {
        if (await Model<TRelated>.Where(RelationExpressions.Keys<TRelated>(ids)).Count() != ids.Length)
            throw new ModelNotFoundException(typeof(TRelated), string.Join(", ", ids));
    }

    string[] IdentityColumns() => typeColumn is null ? [parentKey, relatedKey] : [parentKey, relatedKey, typeColumn];
    string[] UpdateColumns(Dictionary<string, object?> row) => row.Keys.Except(IdentityColumns()).Where(c => c != "created_at").ToArray();

    Dictionary<string, object?> Row(object id, object? attributes)
    {
        var row = Attributes(attributes);
        row[parentKey] = parent.GetKey();
        row[relatedKey] = id;
        if (typeColumn is not null) row[typeColumn] = alias;
        if (timestamps) { row["created_at"] = Date.UtcNow.UtcDateTime; row["updated_at"] = row["created_at"]; }
        return row;
    }

    Dictionary<string, object?> Attributes(object? attributes)
    {
        var values = new Dictionary<string, object?>();
        foreach (var (name, value) in Naming.ToDictionary(attributes))
        {
            var column = Column(name);
            if (IdentityColumns().Contains(column, StringComparer.OrdinalIgnoreCase))
                throw new ArgumentException("Pivot attributes cannot replace relationship keys or the morph type.");
            var property = PivotProperty(column);
            var parsed = property is null ? value : Values.To(value, property.ClrType);
            values[column] = property?.GetTypeMapping().Converter?.ConvertToProvider(parsed) ?? parsed;
        }
        return values;
    }

    IProperty? PivotProperty(string name)
    {
        if (navigation is null) return null;
        var store = StoreObjectIdentifier.Table(table, navigation.JoinEntityType.GetSchema());
        return navigation.JoinEntityType.GetProperties().FirstOrDefault(p => Naming.Normalize(p.Name) == Naming.Normalize(name) ||
            Naming.Normalize(p.GetColumnName(store)!) == Naming.Normalize(name));
    }

    string Column(string name)
    {
        if (navigation is null) return Identifier(name);
        var property = PivotProperty(name) ?? throw new ArgumentException($"Unknown pivot column '{name}'. Declare it with [PivotColumn].");
        return property.GetColumnName(StoreObjectIdentifier.Table(table, navigation.JoinEntityType.GetSchema()))!;
    }

    static string Identifier(string name)
    {
        name = name.Trim();
        if (name.Length == 0 || !(char.IsLetter(name[0]) || name[0] == '_') || name.Any(c => !char.IsLetterOrDigit(c) && c != '_'))
            throw new ArgumentException("Use an unqualified pivot column name.", nameof(name));
        return name;
    }

    bool Belongs(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry) =>
        navigation is not null && entry.Metadata == navigation.JoinEntityType &&
        Equals(entry.Property(navigation.ForeignKey.Properties.Single().Name).CurrentValue, parent.GetKey());

    void EnsureClean()
    {
        Check();
        db.ChangeTracker.DetectChanges();
        if (db.ChangeTracker.Entries().Any(e => Belongs(e) && e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Save pending changes to this navigation before using pivot helpers.");
    }

    async Task Reload()
    {
        if (navigation is null) return;
        var entry = db.Entry(parent);
        if (entry.State == EntityState.Detached) return;
        var collection = entry.Collection(navigation.Name);
        if (!collection.IsLoaded && !db.ChangeTracker.Entries().Any(Belongs)) return;
        if (collection.CurrentValue is ICollection<TRelated> items) items.Clear();
        db.ChangeTracker.DetectChanges();
        foreach (var pivot in db.ChangeTracker.Entries().Where(Belongs).ToArray()) pivot.State = EntityState.Detached;
        collection.IsLoaded = false;
        await collection.LoadAsync();
    }
}
