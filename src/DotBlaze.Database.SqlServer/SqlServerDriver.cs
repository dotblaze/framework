using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Configuration;

namespace DotBlaze.Drivers;

/// <summary>SQL Server driver ("sqlsrv").</summary>
public sealed class SqlServerDriver : IDatabaseDriver
{
    public void Configure(DbContextOptionsBuilder options, IConfigurationSection connection, string contentRoot)
    {
        var cs = connection["connection_string"] ?? new SqlConnectionStringBuilder
        {
            DataSource = $"{connection["host"] ?? "127.0.0.1"},{connection["port"] ?? "1433"}",
            InitialCatalog = connection["database"],
            UserID = connection["username"],
            Password = connection["password"],
            // Off by default; enable for local servers with a self-signed certificate.
            TrustServerCertificate = bool.Parse(connection["trust_server_certificate"] ?? "false"),
        }.ConnectionString;
        options.UseSqlServer(cs);
    }

    public void Identity(AddColumnOperation column)
    {
        column.AddAnnotation("SqlServer:ValueGenerationStrategy", SqlServerValueGenerationStrategy.IdentityColumn);
        column.AddAnnotation("SqlServer:Identity", "1, 1");
    }

    public IEnumerable<string> ChangeColumn(ColumnChange c)
    {
        var table = c.Quote(c.Table);
        // A default is a constraint with a generated name, and the column cannot change while it exists.
        yield return $"""
            DECLARE @name nvarchar(max) = (SELECT QUOTENAME(d.name) FROM sys.default_constraints d
                JOIN sys.columns c ON c.object_id = d.parent_object_id AND c.column_id = d.parent_column_id
                WHERE d.parent_object_id = OBJECT_ID({Literal(table)}) AND c.name = {Literal(c.Column)});
            IF @name IS NOT NULL EXEC(N'ALTER TABLE {table.Replace("'", "''")} DROP CONSTRAINT ' + @name);
            """;
        yield return $"ALTER TABLE {table} ALTER COLUMN {c.Quote(c.Column)} {c.Type} {(c.Nullable ? "NULL" : "NOT NULL")}";
        if (c.Default is not null && !c.AutoIncrement) yield return $"ALTER TABLE {table} ADD DEFAULT {c.Default} FOR {c.Quote(c.Column)}";
    }

    // The new name is taken literally, without brackets.
    public string RenameColumn(string table, string from, string to) =>
        $"EXEC sp_rename {Literal($"{table}.{from}")}, {Literal(to[1..^1].Replace("]]", "]"))}, N'COLUMN'";

    public string DropIndex(string table, string index) => $"DROP INDEX {index} ON {table}";

    static string Literal(string value) => $"N'{value.Replace("'", "''")}'";

    public async Task DropAllTables(DbConnection connection)
    {
        // Foreign keys first, otherwise tables that are still referenced cannot be dropped.
        foreach (var sql in await Strings(connection,
                     "SELECT 'ALTER TABLE ' + QUOTENAME(OBJECT_SCHEMA_NAME(parent_object_id)) + '.' + QUOTENAME(OBJECT_NAME(parent_object_id)) + ' DROP CONSTRAINT ' + QUOTENAME(name) FROM sys.foreign_keys"))
            await Run(connection, sql);
        foreach (var table in await Strings(connection, "SELECT QUOTENAME(SCHEMA_NAME(schema_id)) + '.' + QUOTENAME(name) FROM sys.tables"))
            await Run(connection, $"DROP TABLE {table}");
    }

    static async Task<List<string>> Strings(DbConnection connection, string sql)
    {
        var result = new List<string>();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) result.Add(reader.GetString(0));
        return result;
    }

    static async Task Run(DbConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
