using System.Text.Json;

namespace DotBlaze;

/// <summary>
/// Eloquent-style active record on top of EF Core. The DbContext comes from the active scope.
/// Relations are navigation properties; load them with With() (eager) or Load() (afterwards). There is no lazy loading.
/// </summary>
public abstract partial class Model<T> : IModel where T : Model<T>, new()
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
    public static void AddGlobalScope(string name, Expression<Func<T, bool>> predicate)
    {
        if (string.IsNullOrWhiteSpace(name) || name == "SoftDeletes") throw new ArgumentException("Use a non-empty custom scope name.", nameof(name));
        if (Facade.Resolve<DatabaseManager>().HasContexts) throw new InvalidOperationException("Register global scopes before using a database context in this scope.");
        var config = Facade.Resolve<DatabaseConfig>();
        config.Scopes.GetOrAdd(typeof(T), _ => new())[name] = new ModelScope(predicate);
        Interlocked.Increment(ref config.ScopeVersion);
    }
    public static Query<T> WithoutGlobalScope(string name) => Query().WithoutGlobalScope(name);
    public static Query<T> WithoutGlobalScopes() => Query().WithoutGlobalScopes();
    public static Task<T> FirstOrNew(object attributes, object? values = null) => Query().FirstOrNew(attributes, values);
    public static Task<T> FirstOrCreate(object attributes, object? values = null) => Query().FirstOrCreate(attributes, values);
    public static Task<T> UpdateOrCreate(object attributes, object? values = null) => Query().UpdateOrCreate(attributes, values);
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

    [System.ComponentModel.DataAnnotations.Schema.NotMapped, System.Text.Json.Serialization.JsonIgnore]
    public bool Exists => ModelState.Of(this).Exists;
    [System.ComponentModel.DataAnnotations.Schema.NotMapped, System.Text.Json.Serialization.JsonIgnore]
    public bool WasRecentlyCreated => ModelState.Of(this).WasRecentlyCreated;

    public Task Save() => ModelPersistence.Save(this, Db);
    public Task SaveQuietly() => Model.WithoutEvents(Save);
    Task IModel.SaveQuietly() => ModelPersistence.Save(this, Db, quiet: true, timestamps: false);
    public static Task WithoutEvents(Func<Task> work) => Model.WithoutEvents(work);
    public static Task<TResult> WithoutEvents<TResult>(Func<Task<TResult>> work) => Model.WithoutEvents(work);

    async Task IModel.BeforeSave(bool quiet, bool timestamps)
    {
        if (!quiet) await Dispatch(new Saving<T>((T)this));
        if (Exists && !IsDirty()) return;
        if (!quiet) await Dispatch(Exists ? new Updating<T>((T)this) : new Creating<T>((T)this));
        foreach (var (prop, cast) in Meta.SetCasts) prop.SetValue(this, cast.Set(prop.GetValue(this)));
        if (!timestamps) return;
        var now = Date.UtcNow.UtcDateTime;
        if (!Exists && Meta.CreatedAt is { } created && (created.GetValue(this) is null || created.GetValue(this) is DateTime d && d == default)) created.SetValue(this, now);
        Meta.UpdatedAt?.SetValue(this, now);
    }

    async Task IModel.AfterSave(bool creating, bool changed, bool quiet)
    {
        if (quiet) return;
        if (creating || changed) await Dispatch(creating ? new Created<T>((T)this) : new Updated<T>((T)this));
        await Dispatch(new Saved<T>((T)this));
    }

    static Task Dispatch(object e) => Model.EventsSuppressed ? Task.CompletedTask : Event.Dispatch(e);

    public Task Update(object attributes)
    {
        Fill(attributes);
        return Save();
    }

    /// <summary>Delete. For <see cref="ISoftDeletes"/> models, only DeletedAt is set.</summary>
    public async Task Delete()
    {
        if (!Exists) return;
        await Dispatch(new Deleting<T>((T)this));
        if (this is ISoftDeletes soft)
        {
            soft.DeletedAt = Date.UtcNow.UtcDateTime;
            Meta.UpdatedAt?.SetValue(this, Date.UtcNow.UtcDateTime);
            await ModelPersistence.SaveColumns(this, Db, "DeletedAt", "UpdatedAt");
            await Dispatch(new Trashed<T>((T)this));
        }
        else await ForceDeleteCore();
        await Dispatch(new Deleted<T>((T)this));
    }

    public async Task ForceDelete()
    {
        if (!Exists) return;
        await Dispatch(new ForceDeleting<T>((T)this));
        await Dispatch(new Deleting<T>((T)this));
        await ForceDeleteCore();
        await Dispatch(new Deleted<T>((T)this));
        await Dispatch(new ForceDeleted<T>((T)this));
    }

    async Task ForceDeleteCore()
    {
        var entry = Db.Entry((T)this);
        var state = ModelState.Of(this);
        var query = Query().WithoutGlobalScopes();
        foreach (var property in entry.Metadata.GetProperties().Where(p => p.IsPrimaryKey() || p.IsConcurrencyToken))
            query = query.Where(Query<T>.EqualProperty(property.Name, state.Original.GetValueOrDefault(property.Name, property.PropertyInfo!.GetValue(this))));
        if (await query.AsQueryable().ExecuteDeleteAsync() == 0) throw new DbUpdateConcurrencyException("The model was deleted or changed by another writer.");
        entry.State = EntityState.Detached;
        state.Exists = false;
    }

    public async Task Restore()
    {
        if (this is not ISoftDeletes soft) throw new InvalidOperationException($"{typeof(T).Name} does not use ISoftDeletes.");
        await Dispatch(new Restoring<T>((T)this));
        soft.DeletedAt = null;
        await Save();
        await Dispatch(new Restored<T>((T)this));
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

    async Task IModel.Reload() => await Refresh();

    public async Task<T> Refresh()
    {
        await AttachedEntry().ReloadAsync();
        ModelState.Of(this).Capture(this, Db.Model.FindEntityType(typeof(T))!);
        return (T)this;
    }

    public Task<T?> Fresh() => Query().WithoutGlobalScopes().AsNoTracking().Find(GetKey()!);

    public T Replicate(params string[] except)
    {
        var copy = new T();
        var entry = Db.Entry((T)this);
        var target = entry.Context.Entry(copy);
        var ignored = except.Select(Naming.Normalize).ToHashSet();
        foreach (var prop in entry.Metadata.GetProperties().Where(p => !p.IsPrimaryKey() && p.PropertyInfo is not null && p.Name is not ("CreatedAt" or "UpdatedAt")))
            if (!ignored.Contains(Naming.Normalize(prop.Name)))
                target.Property(prop.Name).CurrentValue = prop.GetValueComparer()?.Snapshot(prop.GetGetter().GetClrValue(this)) ?? prop.GetGetter().GetClrValue(this);
        return copy;
    }

    /// <summary>True if there are unsaved changes (or on specific properties).</summary>
    public bool IsDirty(string? property = null) => GetDirty().Keys.Any(k => property is null || Naming.Normalize(k) == Naming.Normalize(property));
    public bool IsClean(string? property = null) => !IsDirty(property);

    public Dictionary<string, object?> GetDirty() => ModelState.Of(this).Dirty(this, Db.Model.FindEntityType(typeof(T))!);

    public Dictionary<string, object?> GetOriginal() => CopyValues(ModelState.Of(this).Original);
    public object? GetOriginal(string property) => GetOriginal().FirstOrDefault(p => Naming.Normalize(p.Key) == Naming.Normalize(property)).Value;
    public Dictionary<string, object?> GetChanges() => CopyValues(ModelState.Of(this).Changes);
    public bool WasChanged(string? property = null) => GetChanges().Keys.Any(k => property is null || Naming.Normalize(k) == Naming.Normalize(property));

    Dictionary<string, object?> CopyValues(Dictionary<string, object?> values)
    {
        var type = Db.Model.FindEntityType(typeof(T))!;
        return values.ToDictionary(p => p.Key, p => type.FindProperty(p.Key)?.GetValueComparer()?.Snapshot(p.Value) ?? p.Value);
    }

    public object? GetKey() => Db.Entry((T)this).Metadata.FindPrimaryKey()!.Properties[0].PropertyInfo!.GetValue(this);

    public string ToJson() => JsonSerializer.Serialize((T)this, ModelJson.Options);

    public T MakeHidden(params string[] properties)
    {
        var state = ModelState.Of(this);
        foreach (var name in properties.Select(Naming.Normalize)) { state.Hidden.Add(name); state.Visible.Remove(name); }
        return (T)this;
    }

    public T MakeVisible(params string[] properties)
    {
        var state = ModelState.Of(this);
        foreach (var name in properties.Select(Naming.Normalize)) { state.Visible.Add(name); state.Hidden.Remove(name); }
        return (T)this;
    }

    public T Append(params string[] properties)
    {
        foreach (var name in properties)
        {
            if (!typeof(T).GetProperties().Any(p => Naming.Normalize(p.Name) == Naming.Normalize(name) && p.GetMethod is { IsPublic: true } && p.GetIndexParameters().Length == 0))
                throw new ArgumentException($"{typeof(T).Name} has no property '{name}'.");
            ModelState.Of(this).Appended.Add(Naming.Normalize(name));
        }
        return (T)this;
    }

    public object? GetAttribute(string name)
    {
        var normalized = Naming.Normalize(name);
        var extra = ModelState.Of(this).Extras.FirstOrDefault(p => Naming.Normalize(p.Key) == normalized);
        return extra.Key is not null ? extra.Value : typeof(T).GetProperties()
            .FirstOrDefault(p => Naming.Normalize(p.Name) == normalized && p.GetIndexParameters().Length == 0)?.GetValue(this);
    }
    public TValue? GetAttribute<TValue>(string name) => GetAttribute(name) is { } value ? (TValue?)Values.To(value, typeof(TValue)) : default;

    [System.ComponentModel.DataAnnotations.Schema.NotMapped, System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyDictionary<string, object?> Pivot => ModelState.Of(this).Extras.GetValueOrDefault("pivot") as IReadOnlyDictionary<string, object?> ?? new Dictionary<string, object?>();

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
    Task Reload();
    Task Save();
    Task SaveQuietly();
    Task BeforeSave(bool quiet, bool timestamps);
    Task AfterSave(bool creating, bool changed, bool quiet);
}
