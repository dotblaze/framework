using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace DotBlaze;

/// <summary>
/// Laravel-style migration. Name (ordering) comes from <see cref="MigrationAttribute"/>, e.g.
/// <c>[Migration("2026_01_01_000000_create_users_table")]</c>.
/// </summary>
public abstract class Migration
{
    /// <summary>Connection the migration runs on; null = default.</summary>
    public virtual string? Connection => null;
    public abstract void Up();
    public abstract void Down();
}

[AttributeUsage(AttributeTargets.Class)]
public sealed class MigrationAttribute(string name) : Attribute { public string Name => name; }

/// <summary>Schema builder; can only be used inside a migration's Up()/Down().</summary>
public static class Schema
{
    static readonly AsyncLocal<SchemaContext?> current = new();

    internal sealed record SchemaContext(List<MigrationOperation> Operations, IDatabaseDriver Driver, Func<string, string> Quote, DotBlazeDbContext? Db);

    internal static List<MigrationOperation> Record(IDatabaseDriver driver, Func<string, string> quote, Action migration, DotBlazeDbContext? db = null)
    {
        var context = new SchemaContext([], driver, quote, db);
        var previous = current.Value;
        current.Value = context;
        try { migration(); }
        finally { current.Value = previous; }
        return context.Operations;
    }

    static SchemaContext Context => current.Value
        ?? throw new InvalidOperationException("Schema can only be used inside a migration's Up()/Down() (run it through `migrate`).");

    public static void Create(string table, Action<Blueprint> define)
    {
        var blueprint = new Blueprint(table);
        define(blueprint);
        Context.Operations.AddRange(blueprint.ToCreate(Context.Driver));
    }

    public static void Table(string table, Action<Blueprint> define)
    {
        var blueprint = new Blueprint(table);
        define(blueprint);
        Context.Operations.AddRange(blueprint.ToAlter(Context));
    }

    /// <summary>
    /// Whether the table exists on the migration's connection. It looks at the database, so it does not see changes that this
    /// same migration has only described so far.
    /// </summary>
    public static bool HasTable(string table) => Columns(table) is not null;

    /// <summary>Whether the table exists and has all of these columns, see <see cref="HasTable"/>.</summary>
    public static bool HasColumn(string table, params string[] columns) =>
        Columns(table) is { } existing && columns.All(c => existing.Contains(c, StringComparer.OrdinalIgnoreCase));

    static List<string>? Columns(string table)
    {
        var (context, db) = (Context, Context.Db ?? throw new InvalidOperationException("No database connection."));
        db.Database.OpenConnection();   // outside the try: a failed connection is not a missing table
        try
        {
            using var command = db.Database.GetDbConnection().CreateCommand();
            context.Driver.ConfigureCommand(command);
            command.CommandText = $"SELECT * FROM {context.Quote(table)} WHERE 1 = 0";
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            try
            {
                using var reader = command.ExecuteReader();
                return Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToList();
            }
            catch (System.Data.Common.DbException) { return null; }
        }
        finally { db.Database.CloseConnection(); }
    }

    public static void Drop(string table) => Context.Operations.Add(new DropTableOperation { Name = table });

    /// <summary>Record trusted, provider-specific DDL in the current migration.</summary>
    public static void Sql(string sql) => Context.Operations.Add(new SqlOperation { Sql = sql });

    public static void DropIfExists(string table) =>
        Context.Operations.Add(new SqlOperation { Sql = Context.Driver.DropTableIfExists(Context.Quote(table)) });

    /// <summary>
    /// Enable pgvector (<c>CREATE EXTENSION IF NOT EXISTS vector</c>) before creating <see cref="Blueprint.Vector"/> columns.
    /// Does nothing on databases without native vectors.
    /// </summary>
    public static void EnsureVectorExtensionExists()
    {
        if (Context.Driver.SupportsVectors) Context.Operations.Add(new SqlOperation { Sql = "CREATE EXTENSION IF NOT EXISTS vector" });
    }

    public static void Rename(string from, string to) =>
        Context.Operations.Add(new RenameTableOperation { Name = from, NewName = to });
}

public sealed class Blueprint(string table)
{
    readonly List<ColumnDefinition> columns = [];
    readonly List<(string[] Columns, bool Unique, string? Name)> indexes = [];
    readonly List<string> drops = [], dropIndexes = [], dropForeigns = [];
    readonly List<(string From, string To)> renames = [];
    string[]? primary;

    public string TableName => table;

    ColumnDefinition Add(string name, Type type) { var c = new ColumnDefinition(name, type); columns.Add(c); return c; }

    /// <summary>Auto-increment bigint primary key (like $table->id()). Model: <c>public long Id</c>.</summary>
    public ColumnDefinition Id(string name = "id") => Add(name, typeof(long)).AutoIncrement();
    /// <summary>Auto-increment int primary key. Model: <c>public int Id</c>.</summary>
    public ColumnDefinition Increments(string name) => Add(name, typeof(int)).AutoIncrement();
    public ColumnDefinition String(string name, int length = 255) => Add(name, typeof(string)).Length(length);
    public ColumnDefinition Text(string name) => Add(name, typeof(string));
    public ColumnDefinition Json(string name) => Add(name, typeof(string));
    public ColumnDefinition Integer(string name) => Add(name, typeof(int));
    public ColumnDefinition BigInteger(string name) => Add(name, typeof(long));
    public ColumnDefinition SmallInteger(string name) => Add(name, typeof(short));
    public ColumnDefinition Boolean(string name) => Add(name, typeof(bool));
    public ColumnDefinition Decimal(string name, int precision = 8, int scale = 2) => Add(name, typeof(decimal)).Precision(precision, scale);
    public ColumnDefinition Double(string name) => Add(name, typeof(double));
    public ColumnDefinition Date(string name) => Add(name, typeof(DateOnly));
    public ColumnDefinition DateTime(string name) => Add(name, typeof(DateTime));
    public ColumnDefinition Timestamp(string name) => DateTime(name);
    public ColumnDefinition Uuid(string name) => Add(name, typeof(Guid));
    public ColumnDefinition Binary(string name) => Add(name, typeof(byte[]));
    /// <summary>
    /// Embedding vector: <c>vector(dimensions)</c> on PostgreSQL (pgvector, see <see cref="Schema.EnsureVectorExtensionExists"/>),
    /// a JSON text column elsewhere. <c>.Index()</c> adds an HNSW cosine index on PostgreSQL. Model: <c>float[]</c>.
    /// </summary>
    public ColumnDefinition Vector(string name, int dimensions)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(dimensions, 1);
        return Add(name, typeof(string)).Dimensions(dimensions);
    }

    /// <summary>Bigint column for a foreign key; follow with .Constrained().</summary>
    public ColumnDefinition ForeignId(string name) => Add(name, typeof(long));

    public void Timestamps()
    {
        DateTime("created_at").Nullable();
        DateTime("updated_at").Nullable();
    }

    public void SoftDeletes() => DateTime("deleted_at").Nullable();
    public void RememberToken() => String("remember_token", 100).Nullable();

    public void Primary(params string[] names) => primary = names;
    public void Index(params string[] names) => indexes.Add((names, false, null));
    public void Index(string[] names, string name) => indexes.Add((names, false, name));
    public void Unique(params string[] names) => indexes.Add((names, true, null));
    public void DropColumn(params string[] names) => drops.AddRange(names);

    /// <summary>Rename a column. Indexes and foreign keys keep their names.</summary>
    public void RenameColumn(string from, string to) => renames.Add((from, to));

    /// <summary>Drop the index on these columns (named <c>{table}_{columns}_index</c>).</summary>
    public void DropIndex(params string[] columns) => dropIndexes.Add(IndexName(columns, unique: false));
    /// <summary>Drop the unique index on these columns (named <c>{table}_{columns}_unique</c>).</summary>
    public void DropUnique(params string[] columns) => dropIndexes.Add(IndexName(columns, unique: true));
    /// <summary>Drop an index, unique or not, by its own name.</summary>
    public void DropIndexNamed(string name) => dropIndexes.Add(name);

    /// <summary>Drop the foreign key of a column (named <c>{table}_{column}_foreign</c>). The column stays.</summary>
    public void DropForeign(string column) => dropForeigns.Add($"{table}_{column}_foreign");
    /// <summary>Drop a foreign key by its own name.</summary>
    public void DropForeignNamed(string name) => dropForeigns.Add(name);
    /// <summary>Drop a column together with its foreign key.</summary>
    public void DropConstrainedForeignId(string column)
    {
        DropForeign(column);
        DropColumn(column);
    }

    string IndexName(string[] columns, bool unique) => $"{table}_{string.Join("_", columns)}_{(unique ? "unique" : "index")}";

    internal IEnumerable<MigrationOperation> ToCreate(IDatabaseDriver driver)
    {
        if (columns.Any(c => c.IsChange) || drops.Count + renames.Count + dropIndexes.Count + dropForeigns.Count > 0)
            throw new InvalidOperationException($"Change, rename, and drop only work on an existing table: use Schema.Table(\"{table}\", ...).");
        var create = new CreateTableOperation { Name = table };
        foreach (var c in columns) create.Columns.Add(c.ToOperation(table, driver));

        var keys = primary ?? columns.Where(c => c.IsAutoIncrement).Select(c => c.Name).ToArray();
        if (keys.Length > 0) create.PrimaryKey = new AddPrimaryKeyOperation { Table = table, Name = $"pk_{table}", Columns = keys };

        foreach (var c in columns.Where(c => c.Foreign is not null)) create.ForeignKeys.Add(c.ToForeignKey(table));

        return [create, .. IndexOperations(driver)];
    }

    // Drops first, then renames, so one Schema.Table can replace a column: drop or rename "title", then add a new "title".
    internal IEnumerable<MigrationOperation> ToAlter(Schema.SchemaContext context)
    {
        var (driver, quote) = (context.Driver, context.Quote);
        var sqlite = driver is SqliteDriver;
        static SqlOperation Sql(string sql) => new() { Sql = sql };

        if (sqlite && dropForeigns.Count > 0) yield return new SqliteRebuild(table) { DropForeignKeys = dropForeigns };
        else foreach (var name in dropForeigns) yield return Sql(driver.DropForeignKey(quote(table), quote(name)));
        foreach (var name in dropIndexes) yield return Sql(driver.DropIndex(quote(table), quote(name)));
        // EF's SQLite rebuild requires a model. DotBlaze migrations operate without one.
        foreach (var name in drops)
            yield return sqlite
                ? Sql($"ALTER TABLE {quote(table)} DROP COLUMN {quote(name)}")
                : new DropColumnOperation { Table = table, Name = name };
        foreach (var (from, to) in renames) yield return Sql(driver.RenameColumn(quote(table), quote(from), quote(to)));

        foreach (var c in columns.Where(c => !c.IsChange)) yield return c.ToOperation(table, driver);
        var foreign = columns.Where(c => c.Foreign is not null).Select(c => c.ToForeignKey(table)).ToList();
        if (sqlite)
        {
            var changes = columns.Where(c => c.IsChange).Select(c => c.ToOperation(table, driver)).ToList();
            if (changes.Count + foreign.Count > 0) yield return new SqliteRebuild(table) { Columns = changes, AddForeignKeys = foreign };
        }
        else
        {
            foreach (var c in columns.Where(c => c.IsChange))
                foreach (var sql in driver.ChangeColumn(c.ToChange(table, context))) yield return Sql(sql);
            foreach (var key in foreign) yield return key;
        }
        foreach (var op in IndexOperations(driver)) yield return op;
    }

    IEnumerable<MigrationOperation> IndexOperations(IDatabaseDriver driver)
    {
        var all = indexes.Concat(columns.Where(c => c.IndexKind is not null).Select(c => (new[] { c.Name }, c.IndexKind == true, (string?)null)));
        foreach (var (names, unique, name) in all)
        {
            var vector = names.Length == 1 && columns.Any(c => c.Name == names[0] && c.VectorDimensions is not null);
            if (vector && !driver.SupportsVectors) continue;   // a JSON text column: nothing useful to index
            var index = new CreateIndexOperation
            {
                Table = table,
                Name = name ?? IndexName(names, unique),
                Columns = names,
                IsUnique = unique,
            };
            if (vector)
            {
                index.AddAnnotation("Npgsql:IndexMethod", "hnsw");
                index.AddAnnotation("Npgsql:IndexOperators", new[] { "vector_cosine_ops" });
            }
            yield return index;
        }
    }
}

public sealed class ColumnDefinition(string name, Type type)
{
    public string Name => name;
    internal bool IsAutoIncrement { get; private set; }
    internal bool? IndexKind { get; private set; }   // null = no index, true = unique, false = regular index
    internal (string Table, string Column, ReferentialAction OnDelete)? Foreign { get; private set; }
    internal int? VectorDimensions { get; private set; }

    bool nullable;
    object? defaultValue;
    string? defaultSql;
    int? length, precision, scale;

    public ColumnDefinition Nullable(bool value = true) { nullable = value; return this; }
    public ColumnDefinition Default(object? value) { defaultValue = value; return this; }
    public ColumnDefinition DefaultSql(string sql) { defaultSql = sql; return this; }
    public ColumnDefinition Unique() { IndexKind = true; return this; }
    public ColumnDefinition Index() { IndexKind = false; return this; }

    /// <summary>
    /// Give an existing column this definition: <c>t.String("title", 500).Nullable().Change()</c>. The definition is complete:
    /// a default or <see cref="Nullable"/> that is not repeated is removed. Indexes and foreign keys stay.
    /// </summary>
    public ColumnDefinition Change() { IsChange = true; return this; }
    internal bool IsChange { get; private set; }
    public ColumnDefinition Length(int value) { length = value; return this; }
    public ColumnDefinition Precision(int p, int s) { precision = p; scale = s; return this; }
    internal ColumnDefinition AutoIncrement() { IsAutoIncrement = true; return this; }
    internal ColumnDefinition Dimensions(int value) { VectorDimensions = value; return this; }

    /// <summary>Foreign key to a table (default: column name without "_id", pluralized) column "id".</summary>
    public ColumnDefinition Constrained(string? table = null, string column = "id")
    {
        Foreign = (table ?? Naming.Plural(name.EndsWith("_id") ? name[..^3] : name), column, ReferentialAction.NoAction);
        return this;
    }

    public ColumnDefinition CascadeOnDelete() => OnDelete(ReferentialAction.Cascade);
    public ColumnDefinition NullOnDelete() => OnDelete(ReferentialAction.SetNull);

    ColumnDefinition OnDelete(ReferentialAction action)
    {
        if (Foreign is not { } f) throw new InvalidOperationException("Call Constrained() first.");
        Foreign = f with { OnDelete = action };
        return this;
    }

    internal ColumnChange ToChange(string table, Schema.SchemaContext context)
    {
        var op = ToOperation(table, context.Driver);
        var types = (context.Db ?? throw new InvalidOperationException("No database connection.")).GetService<IRelationalTypeMappingSource>();
        var store = op.ColumnType ?? types.FindMapping(type: type, storeTypeName: null, size: length, precision: precision, scale: scale)?.StoreType
            ?? throw new NotSupportedException($"No database type for {type.Name}.");
        var sql = defaultSql ?? (defaultValue is null ? null : types.GetMappingForValue(defaultValue).GenerateSqlLiteral(defaultValue));
        return new(table, name, store, type, op.IsNullable, sql, IsAutoIncrement, context.Quote);
    }

    internal AddColumnOperation ToOperation(string table, IDatabaseDriver driver)
    {
        var op = new AddColumnOperation
        {
            Table = table,
            Name = name,
            ClrType = type,
            IsNullable = nullable,
            MaxLength = length,
            Precision = precision,
            Scale = scale,
            DefaultValue = defaultValue,
            DefaultValueSql = defaultSql,
        };
        driver.ConfigureColumn(op);
        if (IsAutoIncrement) driver.Identity(op);
        if (VectorDimensions is { } dimensions && driver.SupportsVectors) op.ColumnType = $"vector({dimensions})";
        return op;
    }

    internal AddForeignKeyOperation ToForeignKey(string table) => new()
    {
        Table = table,
        Name = $"{table}_{name}_foreign",
        Columns = [name],
        PrincipalTable = Foreign!.Value.Table,
        PrincipalColumns = [Foreign.Value.Column],
        OnDelete = Foreign.Value.OnDelete,
    };
}
