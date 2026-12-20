using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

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

    internal sealed record SchemaContext(List<MigrationOperation> Operations, IDatabaseDriver Driver, Func<string, string> Quote);

    internal static List<MigrationOperation> Record(IDatabaseDriver driver, Func<string, string> quote, Action migration)
    {
        var context = new SchemaContext([], driver, quote);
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
        Context.Operations.AddRange(blueprint.ToAlter(Context.Driver, Context.Quote));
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
    readonly List<string> drops = [];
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

    internal IEnumerable<MigrationOperation> ToCreate(IDatabaseDriver driver)
    {
        var create = new CreateTableOperation { Name = table };
        foreach (var c in columns) create.Columns.Add(c.ToOperation(table, driver));

        var keys = primary ?? columns.Where(c => c.IsAutoIncrement).Select(c => c.Name).ToArray();
        if (keys.Length > 0) create.PrimaryKey = new AddPrimaryKeyOperation { Table = table, Name = $"pk_{table}", Columns = keys };

        foreach (var c in columns.Where(c => c.Foreign is not null)) create.ForeignKeys.Add(c.ToForeignKey(table));

        return [create, .. IndexOperations(driver)];
    }

    internal IEnumerable<MigrationOperation> ToAlter(IDatabaseDriver driver, Func<string, string> quote)
    {
        // EF's SQLite rebuild requires a model. DotBlaze migrations operate without one.
        foreach (var name in drops)
            yield return driver is SqliteDriver
                ? new SqlOperation { Sql = $"ALTER TABLE {quote(table)} DROP COLUMN {quote(name)}" }
                : new DropColumnOperation { Table = table, Name = name };
        foreach (var c in columns) yield return c.ToOperation(table, driver);
        foreach (var c in columns.Where(c => c.Foreign is not null)) yield return c.ToForeignKey(table);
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
                Name = name ?? $"{table}_{string.Join("_", names)}_{(unique ? "unique" : "index")}",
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
