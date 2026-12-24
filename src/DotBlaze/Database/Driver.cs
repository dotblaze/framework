using System.Data.Common;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace DotBlaze;

/// <summary>
/// Database drivers. SQLite is in the core package; pgsql, mysql, sqlsrv, and oracle are in separate packages
/// (DotBlaze.Database.Postgres / MySql / SqlServer / Oracle) and are loaded automatically based on the driver name.
/// </summary>
public interface IDatabaseDriver
{
    void Configure(DbContextOptionsBuilder options, IConfigurationSection connection, string contentRoot);

    /// <summary>Mark a column as auto increment (EF provider annotation).</summary>
    void Identity(AddColumnOperation column);

    /// <summary>Apply provider-specific column types before generating migration SQL.</summary>
    void ConfigureColumn(AddColumnOperation column) { }

    /// <summary>Drop all tables (for migrate:fresh).</summary>
    Task DropAllTables(DbConnection connection);

    /// <summary>Configure commands created outside EF Core.</summary>
    void ConfigureCommand(DbCommand command) { }

    /// <summary>Insert with a driver-specific output parameter.</summary>
    Task<long> InsertGetId(DbCommand command, string column) => throw new NotSupportedException();

    /// <summary>Drop a quoted table only if it exists.</summary>
    string DropTableIfExists(string quotedTable) => $"DROP TABLE IF EXISTS {quotedTable}";

    /// <summary>SQL that gives an existing column a new type, nullability, and default (<c>t.String("title", 500).Change()</c>).</summary>
    IEnumerable<string> ChangeColumn(ColumnChange column) =>
        throw new NotSupportedException($"{GetType().Name} cannot change existing columns.");

    /// <summary>Rename a column; the table and column names are quoted.</summary>
    string RenameColumn(string table, string from, string to) => $"ALTER TABLE {table} RENAME COLUMN {from} TO {to}";

    /// <summary>Drop an index; the names are quoted.</summary>
    string DropIndex(string table, string index) => $"DROP INDEX {index}";

    /// <summary>Drop a foreign key constraint; the names are quoted.</summary>
    string DropForeignKey(string table, string constraint) => $"ALTER TABLE {table} DROP CONSTRAINT {constraint}";

    /// <summary>Native vector columns and similarity queries (PostgreSQL with pgvector). Otherwise vectors are stored as JSON text.</summary>
    bool SupportsVectors => false;

    /// <summary>Driver-specific EF model configuration, such as SQL translations for <see cref="VectorSql"/>.</summary>
    void ConfigureModel(ModelBuilder builder) { }
}

/// <summary>The new definition of an existing column.</summary>
/// <param name="Table">Table name as written in the migration.</param>
/// <param name="Column">Column name as written in the migration.</param>
/// <param name="Type">The database type, e.g. <c>character varying(500)</c>.</param>
/// <param name="ClrType">The .NET type of the column.</param>
/// <param name="Nullable">Whether the column accepts NULL.</param>
/// <param name="Default">The default as SQL; null = no default.</param>
/// <param name="AutoIncrement">The column is auto increment (<c>Id</c>, <c>Increments</c>).</param>
/// <param name="Quote">Quotes an identifier.</param>
public sealed record ColumnChange(string Table, string Column, string Type, Type ClrType, bool Nullable, string? Default, bool AutoIncrement, Func<string, string> Quote);

internal static class DatabaseDrivers
{
    static readonly Dictionary<string, string> Packages = new()
    {
        ["pgsql"] = "DotBlaze.Database.Postgres",
        ["mysql"] = "DotBlaze.Database.MySql",
        ["sqlsrv"] = "DotBlaze.Database.SqlServer",
        ["oracle"] = "DotBlaze.Database.Oracle",
    };

    public static IDatabaseDriver Resolve(string driver)
    {
        if (driver == "sqlite") return new SqliteDriver();

        if (!Packages.TryGetValue(driver, out var package))
            throw new InvalidOperationException($"Unknown database driver '{driver}'. Options: sqlite, {string.Join(", ", Packages.Keys)}.");

        Assembly assembly;
        try { assembly = Assembly.Load(new AssemblyName(package)); }
        catch (FileNotFoundException)
        {
            throw new InvalidOperationException($"Driver '{driver}' requires package {package}. Run: dotnet add package {package}");
        }

        var type = assembly.GetTypes().Single(t => typeof(IDatabaseDriver).IsAssignableFrom(t) && !t.IsAbstract);
        return (IDatabaseDriver)Activator.CreateInstance(type)!;
    }

    /// <summary>Run SQL without parameters on an already open connection.</summary>
    public static async Task Execute(DbConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    public static async Task<List<string>> Strings(DbConnection connection, string sql)
    {
        var result = new List<string>();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) result.Add(reader.GetString(0));
        return result;
    }
}

internal sealed class SqliteDriver : IDatabaseDriver
{
    public void Configure(DbContextOptionsBuilder options, IConfigurationSection connection, string contentRoot)
    {
        var cs = connection["connection_string"];
        if (cs is null)
        {
            var database = connection["database"] ?? "database/app.db";
            var path = Path.IsPathRooted(database) ? database : Path.Combine(contentRoot, database);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            cs = $"Data Source={path};Foreign Keys=True";
        }
        options.UseSqlite(cs);
    }

    public void Identity(AddColumnOperation column) => column.AddAnnotation("Sqlite:Autoincrement", true);

    public async Task DropAllTables(DbConnection connection)
    {
        await DatabaseDrivers.Execute(connection, "PRAGMA foreign_keys = OFF");
        foreach (var table in await DatabaseDrivers.Strings(connection,
                     "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'"))
            // Dropping an FTS virtual table also removes its shadow tables.
            await DatabaseDrivers.Execute(connection, $"DROP TABLE IF EXISTS \"{table.Replace("\"", "\"\"")}\"");
        await DatabaseDrivers.Execute(connection, "PRAGMA foreign_keys = ON");
    }
}
