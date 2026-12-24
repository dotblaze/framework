using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DotBlaze;

/// <summary>
/// Marks an assembly as a DotBlaze package: <c>[assembly: DotBlazePackage]</c>. An application that references it discovers
/// its providers, migrations, models, commands, listeners, policies, and live components as if they were its own.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class DotBlazePackageAttribute : Attribute;

/// <summary>Application assembly: source for auto-discovery of models, migrations, listeners, and providers.</summary>
public sealed record AppAssembly(Assembly Assembly)
{
    /// <summary>
    /// The application assembly and the DotBlaze packages it references (assemblies marked
    /// <see cref="DotBlazePackageAttribute"/>): providers, migrations, models, commands, listeners, and live components
    /// are discovered in all of them.
    /// </summary>
    public IReadOnlyList<Assembly> Assemblies { get; } = [Assembly, .. Packages(Assembly)];

    public IEnumerable<Type> Types(Type baseType) => Assemblies.SelectMany(a => a.GetTypes())
        .Where(t => t is { IsAbstract: false, IsClass: true } && baseType.IsAssignableFrom(t) || IsGenericSubclass(t, baseType));

    static IEnumerable<Assembly> Packages(Assembly app)
    {
        var found = new List<Assembly>();
        var seen = new HashSet<string>(StringComparer.Ordinal) { app.GetName().Name! };
        var pending = new Queue<Assembly>([app]);
        void Consider(AssemblyName reference)
        {
            if (!seen.Add(reference.Name!) || reference.Name is "DotBlaze" || IsFramework(reference.Name!)) return;
            Assembly loaded;
            try { loaded = Assembly.Load(reference); }
            catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException) { return; }
            if (loaded.GetCustomAttribute<DotBlazePackageAttribute>() is null) return;
            found.Add(loaded);
            pending.Enqueue(loaded);
        }

        // The compiler only keeps references to assemblies whose types the app uses, so packages installed just for
        // their providers or commands are found through the app's .deps.json (libraries that depend on DotBlaze).
        foreach (var name in DependentsInDepsFile()) Consider(new AssemblyName(name));
        while (pending.TryDequeue(out var assembly))
            foreach (var reference in assembly.GetReferencedAssemblies()) Consider(reference);
        return found;
    }

    static IEnumerable<string> DependentsInDepsFile()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in (AppContext.GetData("APP_CONTEXT_DEPS_FILES") as string ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))   // ';' on every OS
        {
            try
            {
                using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
                if (!json.RootElement.TryGetProperty("targets", out var targets)) continue;
                foreach (var target in targets.EnumerateObject())
                    foreach (var library in target.Value.EnumerateObject())
                        if (library.Value.TryGetProperty("dependencies", out var dependencies) && dependencies.TryGetProperty("DotBlaze", out _))
                            names.Add(library.Name.Split('/')[0]);
            }
            catch (Exception e) when (e is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { }
        }
        return names;
    }

    static bool IsFramework(string name) =>
        name.StartsWith("System", StringComparison.Ordinal) || name.StartsWith("Microsoft.", StringComparison.Ordinal) || name is "netstandard" or "mscorlib";

    static bool IsGenericSubclass(Type t, Type generic)
    {
        if (!generic.IsGenericTypeDefinition || t.IsAbstract || !t.IsClass) return false;
        for (var b = t.BaseType; b is not null; b = b.BaseType)
            if (b.IsGenericType && b.GetGenericTypeDefinition() == generic) return true;
        return false;
    }
}

/// <summary>Connection configuration from config/Database.cs. Singleton.</summary>
public sealed class DatabaseConfig(IConfiguration config, IHostEnvironment env, AppAssembly app)
{
    readonly ConcurrentDictionary<string, (DbContextOptions Options, IDatabaseDriver Driver, ReplicaConfig? Replicas)> connections = new();
    internal readonly ConcurrentDictionary<Type, ConcurrentDictionary<string, ModelScope>> Scopes = new();
    internal int ScopeVersion;
    internal readonly ConcurrentDictionary<string, Type> MorphTypes = new(StringComparer.Ordinal);

    public string Default => config["database:default"] ?? "sqlite";

    /// <summary>Models per connection; this instance's identity is part of the EF model cache key.</summary>
    internal ILookup<string, Type> Models { get; } = app.Types(typeof(Model<>))
        .ToLookup(t => t.GetCustomAttribute<ConnectionAttribute>()?.Name ?? config["database:default"] ?? "sqlite");

    internal (DbContextOptions Options, IDatabaseDriver Driver, ReplicaConfig? Replicas) Connection(string name) => connections.GetOrAdd(name, n =>
    {
        var section = config.GetSection($"database:connections:{n}");
        if (!section.Exists() && n != "sqlite")
            throw new InvalidOperationException($"Database connection '{n}' is not defined in config/Database.cs.");

        var driver = DatabaseDrivers.Resolve(section["driver"] ?? n);
        var builder = new DbContextOptionsBuilder<DotBlazeDbContext>();
        var split = section.GetSection("read").Exists();
        // Several write servers accept the same changes, so any of them will do.
        var writers = section.GetSection("write").Exists() ? ReplicaConfig.Sections(section, "write") : [section];
        driver.Configure(builder, writers[Random.Shared.Next(writers.Count)], env.ContentRootPath);
        builder.ReplaceService<IModelCacheKeyFactory, DotBlazeModelCacheKeyFactory>();
        builder.AddInterceptors(RowLocks.Instance, new QueryInstrumentation(n));
        builder.AddInterceptors(ModelMaterialization.Instance);
        if (!split) return (builder.Options, driver, null);

        // After the row locks, which complete the SQL.
        builder.AddInterceptors(ReadReplicaRouting.Instance);
        var servers = ReplicaConfig.Sections(section, "read").ConvertAll(read =>
        {
            var options = new DbContextOptionsBuilder();
            driver.Configure(options, read, env.ContentRootPath);
            return options.Options;
        });
        return (builder.Options, driver, new ReplicaConfig(servers, section.GetValue("sticky", true)));
    });
}

/// <summary>Emits <see cref="QueryExecuted"/> for every SQL command, when someone listens.</summary>
internal sealed class QueryInstrumentation(string connection) : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
{
    void Executed(System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandExecutedEventData data) =>
        Instrumentation.Emit(() => new QueryExecuted(command.CommandText,
            [.. command.Parameters.Cast<System.Data.Common.DbParameter>().Select(p => new KeyValuePair<string, object?>(p.ParameterName, p.Value is DBNull ? null : p.Value))],
            data.Duration, connection));

    public override System.Data.Common.DbDataReader ReaderExecuted(System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandExecutedEventData eventData, System.Data.Common.DbDataReader result)
    {
        Executed(command, eventData);
        return result;
    }

    public override ValueTask<System.Data.Common.DbDataReader> ReaderExecutedAsync(System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandExecutedEventData eventData, System.Data.Common.DbDataReader result, CancellationToken cancellationToken = default)
    {
        Executed(command, eventData);
        return ValueTask.FromResult(result);
    }

    public override int NonQueryExecuted(System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandExecutedEventData eventData, int result)
    {
        Executed(command, eventData);
        return result;
    }

    public override ValueTask<int> NonQueryExecutedAsync(System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Executed(command, eventData);
        return ValueTask.FromResult(result);
    }

    public override object? ScalarExecuted(System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandExecutedEventData eventData, object? result)
    {
        Executed(command, eventData);
        return result;
    }

    public override ValueTask<object?> ScalarExecutedAsync(System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandExecutedEventData eventData, object? result, CancellationToken cancellationToken = default)
    {
        Executed(command, eventData);
        return ValueTask.FromResult(result);
    }
}

/// <summary>DbContext per connection within one scope (request, job, command).</summary>
public sealed class DatabaseManager(DatabaseConfig config) : IAsyncDisposable
{
    readonly Dictionary<string, DotBlazeDbContext> contexts = [];
    internal bool HasContexts => contexts.Count > 0;

    public string DefaultConnection => config.Default;

    public DotBlazeDbContext Context(string? connection = null)
    {
        connection ??= config.Default;
        if (!contexts.TryGetValue(connection, out var context))
        {
            var (options, driver, replicas) = config.Connection(connection);
            contexts[connection] = context = new DotBlazeDbContext(options, connection, driver, config, replicas);
        }
        return context;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var context in contexts.Values) await context.DisposeAsync();
    }
}

public sealed class DotBlazeDbContext : DbContext
{
    internal DotBlazeDbContext(DbContextOptions options, string connection, IDatabaseDriver driver, DatabaseConfig config, ReplicaConfig? replicas) : base(options)
    {
        ConnectionName = connection;
        Driver = driver;
        Config = config;
        Replica = replicas is null ? null : new ReadReplica(replicas);
    }

    /// <summary>The read server; null when the connection has no <c>read</c> section.</summary>
    internal ReadReplica? Replica { get; }
    internal bool InTransaction => Database.CurrentTransaction is not null || System.Transactions.Transaction.Current is not null;

    public override void Dispose()
    {
        Replica?.Dispose();
        base.Dispose();
    }

    public override async ValueTask DisposeAsync()
    {
        if (Replica is not null) await Replica.DisposeAsync();
        await base.DisposeAsync();
    }

    public string ConnectionName { get; }
    internal IDatabaseDriver Driver { get; }
    internal DatabaseConfig Config { get; }
    internal TValue ScopeValue<TValue>(ModelScope scope, int index) => (TValue)scope.Value(index)!;

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        var models = PendingModels();
        var result = base.SaveChanges(acceptAllChangesOnSuccess);
        SavedModels(models);
        return result;
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var models = PendingModels();
        var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        SavedModels(models);
        return result;
    }

    List<(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry Entry, EntityState State)> PendingModels() =>
        ChangeTracker.Entries().Where(e => e.Entity is IModel && e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(e => (e, e.State)).ToList();

    static void SavedModels(List<(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry Entry, EntityState State)> entries)
    {
        foreach (var (entry, operation) in entries)
        {
            var state = ModelState.Of(entry.Entity);
            state.Exists = operation != EntityState.Deleted;
            if (!state.Exists) continue;
            state.WasRecentlyCreated |= operation == EntityState.Added;
            state.Changes = state.Dirty(entry.Entity, entry.Metadata);
            state.Capture(entry.Entity, entry.Metadata);
        }
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        foreach (var type in Config.Models[ConnectionName])
        {
            ModelConventions.Register(builder, type);
            if (Config.Scopes.TryGetValue(type, out var scopes))
                foreach (var (name, filter) in scopes) builder.Entity(type).HasQueryFilter(ModelScope.Name(type, name), filter.Bind(this));
        }
        // Framework internal tables (created through application migrations, see the create_jobs_table template).
        builder.Entity<JobRecord>();
        builder.Entity<FailedJobRecord>();
        ModelConventions.Register(builder, typeof(DatabaseNotification));
        ModelConventions.Register(builder, typeof(PersonalAccessToken));
        ModelConventions.Apply(builder);
        Driver.ConfigureModel(builder);
    }
}

internal sealed class DotBlazeModelCacheKeyFactory : IModelCacheKeyFactory
{
    public object Create(DbContext context, bool designTime) => context is DotBlazeDbContext r
        ? (r.Config, r.ConnectionName, r.Config.ScopeVersion, designTime)
        : (context.GetType(), designTime);
}

internal static class ModelConventions
{
    public static void Register(ModelBuilder builder, Type type)
    {
        var entity = builder.Entity(type);
        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var cast = prop.GetCustomAttribute<CastAttribute>()?.Type;
            if (cast is null || !typeof(Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter).IsAssignableFrom(cast)) continue;

            // Must be configured here, before EF treats complex types as relations.
            var property = entity.Property(prop.PropertyType, prop.Name)
                .HasConversion(CreateConverter(cast));
            if (cast.IsGenericType && cast.GetGenericTypeDefinition() is var generic && (generic == typeof(JsonCast<>) || generic == typeof(Encrypted<>)))
                property.Metadata.SetValueComparer((Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer)typeof(JsonCast<>).MakeGenericType(cast.GenericTypeArguments)
                    .GetProperty("Comparer", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!);
        }

        if (typeof(ISoftDeletes).IsAssignableFrom(type))
        {
            var p = Expression.Parameter(type, "m");
            var filter = Expression.Lambda(Expression.Equal(
                Expression.Property(p, nameof(ISoftDeletes.DeletedAt)), Expression.Constant(null, typeof(DateTime?))), p);
            entity.HasQueryFilter(ModelScope.Name(type, "SoftDeletes"), filter);
        }
    }

    // EF's built-in converters (e.g. EnumToStringConverter<T>) only have constructors with optional parameters.
    static Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter CreateConverter(Type type)
    {
        var ctor = type.GetConstructors().FirstOrDefault(c => c.GetParameters().All(p => p.IsOptional))
            ?? throw new InvalidOperationException($"Cast {type.Name} needs a constructor without required parameters.");
        return (Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter)ctor.Invoke(ctor.GetParameters().Select(p => p.DefaultValue).ToArray());
    }

    /// <summary>Plural snake_case table names, snake_case columns, pivot "post_tag" with column "post_id".</summary>
    public static void Apply(ModelBuilder builder)
    {
        foreach (var entity in builder.Model.GetEntityTypes().ToArray())
            foreach (var navigation in entity.GetSkipNavigations().ToArray())
            {
                if (navigation.PropertyInfo is not { } property || navigation.JoinEntityType is not { } join) continue;
                var pivot = builder.SharedTypeEntity<Dictionary<string, object>>(join.Name);
                foreach (var column in property.GetCustomAttributes<PivotColumnAttribute>())
                    pivot.Property(column.Type, column.Name).HasColumnName(Naming.Snake(column.Name));
                if (property.IsDefined(typeof(PivotTimestampsAttribute)))
                {
                    pivot.Property<DateTime?>("CreatedAt").HasColumnName("created_at");
                    pivot.Property<DateTime?>("UpdatedAt").HasColumnName("updated_at");
                }
            }
        foreach (var entity in builder.Model.GetEntityTypes())
        {
            if (entity.IsOwned()) continue;

            if (entity.HasSharedClrType && entity.ClrType == typeof(Dictionary<string, object>))
            {
                var fks = entity.GetForeignKeys().ToList();
                if (fks.Count == 2)
                {
                    entity.SetTableName(string.Join("_", fks.Select(fk => Naming.Singular(TableOf(fk.PrincipalEntityType))).Order(StringComparer.Ordinal)));
                    foreach (var fk in fks)
                        foreach (var prop in fk.Properties)
                            prop.SetColumnName(Naming.Singular(TableOf(fk.PrincipalEntityType)) + "_id");
                }
                continue;
            }

            entity.SetTableName(TableOf(entity.ClrType));

            foreach (var prop in entity.GetProperties())
                if (prop.PropertyInfo?.GetCustomAttribute<System.ComponentModel.DataAnnotations.Schema.ColumnAttribute>()?.Name is null)
                    prop.SetColumnName(Naming.Snake(prop.Name));
        }
    }

    internal static string TableOf(IReadOnlyEntityType entity) => TableOf(entity.ClrType);

    internal static string TableOf(Type type) =>
        type.GetCustomAttribute<System.ComponentModel.DataAnnotations.Schema.TableAttribute>()?.Name
        ?? Naming.Plural(Naming.Snake(type.Name));
}
