using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;

namespace DotBlaze;

internal sealed class ModelState
{
    static readonly ConditionalWeakTable<object, ModelState> states = new();
    public static ModelState Of(object model) => states.GetOrCreateValue(model);
    public bool Exists;
    public bool WasRecentlyCreated;
    public Dictionary<string, object?> Original = [];
    public Dictionary<string, object?> Changes = [];
    public Dictionary<string, object?> Extras = [];
    public HashSet<string> Hidden = [], Visible = [], Appended = [];

    public void Capture(object model, IEntityType type)
    {
        Original = type.GetProperties().Where(p => p.PropertyInfo is not null)
            .ToDictionary(p => p.Name, p => p.GetValueComparer()?.Snapshot(p.GetGetter().GetClrValue(model)) ?? p.GetGetter().GetClrValue(model));
    }

    public Dictionary<string, object?> Dirty(object model, IEntityType type) => type.GetProperties().Where(p => p.PropertyInfo is not null &&
        (!Original.TryGetValue(p.Name, out var old) || !(p.GetValueComparer()?.Equals(old, p.GetGetter().GetClrValue(model)) ?? Equals(old, p.GetGetter().GetClrValue(model)))))
        .ToDictionary(p => p.Name, p => p.GetValueComparer()?.Snapshot(p.GetGetter().GetClrValue(model)) ?? p.GetGetter().GetClrValue(model));

    public bool Includes(string name, bool hidden, bool visible, bool restricted, bool computed, bool appended)
    {
        name = Naming.Normalize(name);
        return !Hidden.Contains(name) && (!hidden || Visible.Contains(name)) &&
            (!restricted || visible || Visible.Contains(name)) &&
            (!computed || appended || Appended.Contains(name));
    }
}

internal sealed class ModelMaterialization : IMaterializationInterceptor
{
    public static readonly ModelMaterialization Instance = new();
    public object InitializedInstance(MaterializationInterceptionData data, object entity)
    {
        if (entity is IModel)
        {
            var state = ModelState.Of(entity);
            state.Exists = true;
            state.Capture(entity, data.EntityType);
        }
        return entity;
    }
}

/// <summary>Model-wide operations scoped to the current asynchronous flow.</summary>
public static partial class Model
{
    static readonly AsyncLocal<int> quiet = new();
    internal static bool EventsSuppressed => quiet.Value > 0;

    public static async Task WithoutEvents(Func<Task> work)
    {
        quiet.Value++;
        try { await work(); }
        finally { quiet.Value--; }
    }

    public static async Task<TResult> WithoutEvents<TResult>(Func<Task<TResult>> work)
    {
        quiet.Value++;
        try { return await work(); }
        finally { quiet.Value--; }
    }
}

internal static class ModelPersistence
{
    public static async Task Save(IModel model, DotBlazeDbContext db, bool quiet = false, bool timestamps = true)
    {
        var conflicts = DetachConflict(model, db);
        try
        {
            Attach(model, db);
            var prepared = new HashSet<object>(ReferenceEqualityComparer.Instance);
            List<EntityEntry> models;
            while (true)
            {
                db.ChangeTracker.DetectChanges();
                models = Graph(model, db);
                var pending = models.Where(e => !prepared.Contains(e.Entity)).ToArray();
                if (pending.Length == 0) break;
                foreach (var next in pending)
                {
                    prepared.Add(next.Entity);
                    await ((IModel)next.Entity).BeforeSave(quiet, timestamps);
                }
            }
            db.ChangeTracker.DetectChanges();
            var allowed = models.Select(e => e.Entity).ToHashSet(ReferenceEqualityComparer.Instance);
            foreach (var entry in db.ChangeTracker.Entries().Where(e => e.Metadata.HasSharedClrType))
                if (entry.Metadata.GetForeignKeys().Any(fk => models.Any(m => m.Metadata == fk.PrincipalEntityType &&
                    fk.Properties.Select(p => entry.Property(p.Name).CurrentValue).SequenceEqual(fk.PrincipalKey.Properties.Select(p => m.Property(p.Name).CurrentValue)))))
                    allowed.Add(entry.Entity);
            var changes = models.ToDictionary(e => e.Entity, e => ModelState.Of(e.Entity).Dirty(e.Entity, e.Metadata), ReferenceEqualityComparer.Instance);
            var creating = models.Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToHashSet(ReferenceEqualityComparer.Instance);
            await SaveOnly(db, allowed);
            foreach (var entry in models)
                await ((IModel)entry.Entity).AfterSave(creating.Contains(entry.Entity), changes[entry.Entity].Count > 0, quiet);
        }
        finally
        {
            if (conflicts is not null)
            {
                db.Entry(model).State = EntityState.Detached;
                conflicts.Restore();
            }
        }
    }

    static HeldEntry? DetachConflict(IModel model, DotBlazeDbContext db)
    {
        if (db.Entry(model).State != EntityState.Detached || !ModelState.Of(model).Exists) return null;
        var metadata = db.Model.FindEntityType(model.GetType())!;
        var keys = metadata.FindPrimaryKey()!.Properties;
        var entry = db.ChangeTracker.Entries().FirstOrDefault(e => e.Entity != model && e.Metadata == metadata &&
            keys.All(k => Equals(k.PropertyInfo!.GetValue(e.Entity), k.PropertyInfo.GetValue(model))));
        if (entry is null) return null;
        var held = new HeldEntry(entry);
        entry.State = EntityState.Detached;
        return held;
    }

    internal static void Attach(IModel model, DotBlazeDbContext db)
    {
        if (db.Entry(model).State == EntityState.Detached)
            db.ChangeTracker.TrackGraph(model, node =>
            {
                var entry = node.Entry;
                entry.State = entry.Entity is IModel && !ModelState.Of(entry.Entity).Exists ? EntityState.Added : EntityState.Unchanged;
                if (entry.Entity is IModel && ModelState.Of(entry.Entity).Exists)
                    foreach (var (name, value) in ModelState.Of(entry.Entity).Original)
                        entry.Property(name).OriginalValue = value;
            });
        else if (!ModelState.Of(model).Exists) db.Entry(model).State = EntityState.Added;
    }

    static List<EntityEntry> Graph(IModel root, DotBlazeDbContext db)
    {
        var found = new List<EntityEntry>();
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        void Visit(object model)
        {
            if (!visited.Add(model)) return;
            var entry = db.Entry(model);
            if (model is not IModel || model != root && ModelState.Of(model).Exists) return;
            if (!ModelState.Of(model).Exists) entry.State = EntityState.Added;
            found.Add(entry);
            foreach (var navigation in entry.Navigations)
                if (navigation.CurrentValue is System.Collections.IEnumerable many)
                { foreach (var child in many) Visit(child); }
                else if (navigation.CurrentValue is { } one) Visit(one);
        }
        Visit(root);
        return found;
    }

    public static async Task SaveColumns(IModel model, DotBlazeDbContext db, params string[] names)
    {
        var conflict = DetachConflict(model, db);
        try
        {
            Attach(model, db);
            db.ChangeTracker.DetectChanges();
            var entry = db.Entry(model);
            var current = entry.CurrentValues.Clone();
            var original = entry.OriginalValues.Clone();
            var stateOriginal = new Dictionary<string, object?>(ModelState.Of(model).Original);
            var detect = db.ChangeTracker.AutoDetectChangesEnabled;
            db.ChangeTracker.AutoDetectChangesEnabled = false;
            var saved = false;
            try
            {
                foreach (var property in entry.Properties) property.IsModified = names.Contains(property.Metadata.Name);
                await SaveOnly(db, new(ReferenceEqualityComparer.Instance) { model });
                saved = true;
            }
            finally
            {
                try
                {
                    foreach (var property in entry.Properties)
                        if (!names.Contains(property.Metadata.Name) && (!saved || !property.Metadata.ValueGenerated.HasFlag(ValueGenerated.OnUpdate)))
                        {
                            property.CurrentValue = current[property.Metadata.Name];
                            property.OriginalValue = original[property.Metadata.Name];
                            if (stateOriginal.TryGetValue(property.Metadata.Name, out var before))
                                ModelState.Of(model).Original[property.Metadata.Name] = before;
                        }
                        else if (!saved) property.OriginalValue = original[property.Metadata.Name];
                    entry.DetectChanges();
                }
                finally { db.ChangeTracker.AutoDetectChangesEnabled = detect; }
            }
        }
        finally
        {
            if (conflict is not null) { db.Entry(model).State = EntityState.Detached; conflict.Restore(); }
        }
    }

    static async Task SaveOnly(DotBlazeDbContext db, HashSet<object> allowed)
    {
        var held = db.ChangeTracker.Entries().Where(e => !allowed.Contains(e.Entity) && e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(e => new HeldEntry(e)).ToArray();
        var detect = db.ChangeTracker.AutoDetectChangesEnabled;
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            foreach (var entry in held) entry.Entry.State = entry.State == EntityState.Added ? EntityState.Detached : EntityState.Unchanged;
            foreach (var entry in db.ChangeTracker.Entries().Where(e => allowed.Contains(e.Entity) && e.Metadata.HasSharedClrType && e.State is EntityState.Added or EntityState.Modified))
            {
                var now = Date.UtcNow.UtcDateTime;
                if (entry.Metadata.FindProperty("CreatedAt") is not null && entry.State == EntityState.Added && entry.Property("CreatedAt").CurrentValue is null)
                    entry.Property("CreatedAt").CurrentValue = now;
                if (entry.Metadata.FindProperty("UpdatedAt") is not null) entry.Property("UpdatedAt").CurrentValue = now;
            }
            await db.SaveChangesAsync();
        }
        finally
        {
            try { foreach (var entry in held) entry.Restore(); }
            finally { db.ChangeTracker.AutoDetectChangesEnabled = detect; }
        }
    }

    sealed class HeldEntry(EntityEntry entry)
    {
        public EntityEntry Entry { get; } = entry;
        public EntityState State { get; } = entry.State;
        readonly PropertyValues current = entry.CurrentValues.Clone();
        readonly PropertyValues original = entry.OriginalValues.Clone();
        readonly Dictionary<string, object?> temporary = entry.Properties.Where(p => p.IsTemporary).ToDictionary(p => p.Metadata.Name, p => p.CurrentValue);
        readonly HashSet<string> modified = entry.Properties.Where(p => p.IsModified).Select(p => p.Metadata.Name).ToHashSet();
        public void Restore()
        {
            Entry.State = State;
            Entry.CurrentValues.SetValues(current);
            Entry.OriginalValues.SetValues(original);
            foreach (var (name, value) in temporary) { Entry.Property(name).CurrentValue = value; Entry.Property(name).IsTemporary = true; }
            if (State == EntityState.Modified)
                foreach (var prop in Entry.Properties) prop.IsModified = modified.Contains(prop.Metadata.Name);
        }
    }
}
