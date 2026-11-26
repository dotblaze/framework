using System.Text.Json;

namespace DotBlaze;

/// <summary>
/// Eloquent-style active record on top of EF Core. The DbContext comes from the active scope.
/// Relations are navigation properties; load them with With() (eager) or Load() (afterwards). There is no lazy loading.
/// </summary>
public abstract class Model<T> : IModel where T : Model<T>, new()
{
    static readonly string? ConnectionName = typeof(T).GetCustomAttribute<ConnectionAttribute>()?.Name;

    internal static DotBlazeDbContext Db => Facade.Resolve<DatabaseManager>().Context(ConnectionName);

    // ---- static queries ----
    public static Query<T> Query() => new(Db);
    public static Task<T?> Find(object id) => Query().Find(id);
    public static Task<T> FindOrFail(object id) => Query().FindOrFail(id);
    public static Query<T> Where(Expression<Func<T, bool>> predicate) => Query().Where(predicate);
    public static Query<T> With<TProperty>(Expression<Func<T, TProperty>> navigation) => Query().With(navigation);
    public static Query<T> With(string navigationPath) => Query().With(navigationPath);
    public static Query<T> Scope(Func<Query<T>, Query<T>> scope) => scope(Query());
    public static Query<T> OrderBy<TKey>(Expression<Func<T, TKey>> key) => Query().OrderBy(key);
    public static Query<T> OrderByDesc<TKey>(Expression<Func<T, TKey>> key) => Query().OrderByDesc(key);
    public static Query<T> WithTrashed() => Query().WithTrashed();
    public static Query<T> OnlyTrashed() => Query().OnlyTrashed();
    public static Task<Collection<T>> All() => Query().Get();
    public static Task<Paginator<T>> Paginate(int perPage = 15, int? page = null) => Query().Paginate(perPage, page);

    /// <summary>The application's factory for this model (the <c>Factory&lt;T&gt;</c> subclass), for tests and seeders.</summary>
    public static Factory<T> Factory() => DotBlaze.Factory<T>.Resolve();

    /// <summary>A specific factory, to use its own states: <c>User.Factory&lt;UserFactory&gt;().Unverified()</c>.</summary>
    public static TFactory Factory<TFactory>() where TFactory : Factory<T>, new() => new();

    public static async Task<T> Create(object attributes)
    {
        var model = new T();
        model.Fill(attributes);
        await model.Save();
        return model;
    }

    // ---- instance ----

    /// <summary>Fill properties from an anonymous object / dictionary. Only [Fillable] (or anything not [Guarded]); the rest are ignored.</summary>
    public T Fill(object attributes)
    {
        Meta.EnsureFillable();
        foreach (var (key, value) in Naming.ToDictionary(attributes))
        {
            var prop = Meta.Fillable.FirstOrDefault(p => Naming.Normalize(p.Name) == Naming.Normalize(key));
            if (prop is not null) prop.SetValue(this, Values.To(value, prop.PropertyType));
        }
        return (T)this;
    }

    public async Task Save()
    {
        var db = Db;
        var entry = db.Entry((T)this);
        if (entry.State == EntityState.Detached)
        {
            if (entry.IsKeySet) db.Update((T)this);
            else db.Add((T)this);
        }

        db.ChangeTracker.DetectChanges();
        var creating = entry.State == EntityState.Added;
        if (entry.State == EntityState.Unchanged)
        {
            // Only relationship changes (e.g. many-to-many rows added or removed): save them, without model
            // events or timestamps, like Laravel's attach()/detach().
            if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync();
            return;
        }

        await Event.Dispatch(new Saving<T>((T)this));
        await Event.Dispatch(creating ? new Creating<T>((T)this) : new Updating<T>((T)this));

        foreach (var (prop, cast) in Meta.SetCasts) prop.SetValue(this, cast.Set(prop.GetValue(this)));
        var now = DateTime.UtcNow;
        if (creating && Meta.CreatedAt is { } created && (created.GetValue(this) is null || created.GetValue(this) is DateTime d && d == default)) created.SetValue(this, now);
        Meta.UpdatedAt?.SetValue(this, now);

        await db.SaveChangesAsync();

        await Event.Dispatch(creating ? new Created<T>((T)this) : new Updated<T>((T)this));
        await Event.Dispatch(new Saved<T>((T)this));
    }

    // Saves only the column changes: no model events and no timestamps (e.g. the remember token).
    Task IModel.SaveQuietly()
    {
        var db = Db;
        var entry = db.Entry((T)this);
        if (entry.State == EntityState.Detached)
        {
            if (entry.IsKeySet) db.Update((T)this);
            else db.Add((T)this);
        }
        return db.SaveChangesAsync();
    }

    public Task Update(object attributes)
    {
        Fill(attributes);
        return Save();
    }

    /// <summary>Delete. For <see cref="ISoftDeletes"/> models, only DeletedAt is set.</summary>
    public async Task Delete()
    {
        await Event.Dispatch(new Deleting<T>((T)this));
        if (this is ISoftDeletes soft)
        {
            soft.DeletedAt = DateTime.UtcNow;
            await Save();
        }
        else await ForceDeleteCore();
        await Event.Dispatch(new Deleted<T>((T)this));
    }

    public async Task ForceDelete()
    {
        await Event.Dispatch(new Deleting<T>((T)this));
        await ForceDeleteCore();
        await Event.Dispatch(new Deleted<T>((T)this));
    }

    async Task ForceDeleteCore()
    {
        var db = Db;
        db.Remove((T)this);
        await db.SaveChangesAsync();
    }

    public async Task Restore()
    {
        if (this is not ISoftDeletes soft) throw new InvalidOperationException($"{typeof(T).Name} does not use ISoftDeletes.");
        await Event.Dispatch(new Restoring<T>((T)this));
        soft.DeletedAt = null;
        await Save();
        await Event.Dispatch(new Restored<T>((T)this));
    }

    /// <summary>Register an observer class for this model (or put <see cref="ObservedByAttribute"/> on the model).</summary>
    public static void Observe<TObserver>() => ModelObservers.Register(Facade.Resolve<IEventDispatcher>(), typeof(T), typeof(TObserver));

    public bool Trashed() => this is ISoftDeletes { DeletedAt: not null };

    /// <summary>Load relations after the model is fetched (like $model->load()).</summary>
    public async Task<T> Load<TProperty>(Expression<Func<T, TProperty?>> navigation) where TProperty : class
    {
        var entry = AttachedEntry();
        if (typeof(System.Collections.IEnumerable).IsAssignableFrom(typeof(TProperty)) && typeof(TProperty) != typeof(string))
            await entry.Collection(((MemberExpression)navigation.Body).Member.Name).LoadAsync();
        else
            await entry.Reference(navigation).LoadAsync();
        return (T)this;
    }

    public async Task<T> Refresh()
    {
        await AttachedEntry().ReloadAsync();
        return (T)this;
    }

    /// <summary>True if there are unsaved changes (or on specific properties).</summary>
    public bool IsDirty(string? property = null) => GetDirty().Keys.Any(k => property is null || k == property);

    public Dictionary<string, object?> GetDirty()
    {
        var entry = Db.Entry((T)this);
        if (entry.State == EntityState.Detached) return [];
        entry.DetectChanges();
        return entry.Properties.Where(p => p.IsModified).ToDictionary(p => p.Metadata.Name, p => p.CurrentValue);
    }

    public object? GetKey() => Db.Entry((T)this).Metadata.FindPrimaryKey()!.Properties[0].PropertyInfo!.GetValue(this);

    public string ToJson() => JsonSerializer.Serialize((T)this, ModelJson.Options);

    Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<T> AttachedEntry()
    {
        var db = Db;
        var entry = db.Entry((T)this);
        if (entry.State == EntityState.Detached) db.Attach((T)this);
        return entry;
    }

    static class Meta
    {
        static readonly PropertyInfo[] Settable = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.SetMethod is { IsPublic: true }).ToArray();

        public static readonly PropertyInfo[] Fillable = ResolveFillable();

        public static readonly (PropertyInfo Property, ISetCast Cast)[] SetCasts = Settable
            .Select(p => (p, p.GetCustomAttribute<CastAttribute>()?.Type))
            .Where(x => x.Item2 is not null && typeof(ISetCast).IsAssignableFrom(x.Item2))
            .Select(x => (x.p, (ISetCast)Activator.CreateInstance(x.Item2!)!)).ToArray();

        public static readonly PropertyInfo? CreatedAt = Timestamp("CreatedAt");
        public static readonly PropertyInfo? UpdatedAt = Timestamp("UpdatedAt");

        static PropertyInfo? Timestamp(string name) =>
            Settable.FirstOrDefault(p => p.Name == name && (p.PropertyType == typeof(DateTime) || p.PropertyType == typeof(DateTime?)));

        static PropertyInfo[] ResolveFillable()
        {
            var fillable = Settable.Where(p => p.IsDefined(typeof(FillableAttribute))).ToArray();
            if (fillable.Length > 0) return fillable;

            if (Settable.Any(p => p.IsDefined(typeof(GuardedAttribute))))
                return Settable.Where(p => !p.IsDefined(typeof(GuardedAttribute)) && p.Name != "Id").ToArray();

            return [];
        }

        // Like Laravel: a "totally guarded" model rejects mass assignment with an error instead of silently ignoring it.
        public static void EnsureFillable()
        {
            if (Fillable.Length == 0)
                throw new MassAssignmentException($"{typeof(T).Name} has no [Fillable] or [Guarded] properties; mass assignment is rejected.");
        }
    }
}

/// <summary>Non-generic access to a model instance, for framework code that only knows the object (e.g. the auth user).</summary>
internal interface IModel
{
    Task Save();
    Task SaveQuietly();
}
