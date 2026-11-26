using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

namespace DotBlaze.Drivers;

/// <summary>PostgreSQL driver ("pgsql") on Npgsql.</summary>
public sealed class PostgresDriver : IDatabaseDriver
{
    public void Configure(DbContextOptionsBuilder options, IConfigurationSection connection, string contentRoot)
    {
        var cs = connection["connection_string"] ?? new NpgsqlConnectionStringBuilder
        {
            Host = connection["host"] ?? "127.0.0.1",
            Port = int.Parse(connection["port"] ?? "5432"),
            Database = connection["database"],
            Username = connection["username"],
            Password = connection["password"],
        }.ConnectionString;
        options.UseNpgsql(cs);
    }

    public void Identity(AddColumnOperation column) =>
        column.AddAnnotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn);

    public async Task DropAllTables(DbConnection connection)
    {
        var tables = new List<string>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT tablename FROM pg_tables WHERE schemaname = current_schema()";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) tables.Add(reader.GetString(0));
        }
        if (tables.Count == 0) return;

        await using var drop = connection.CreateCommand();
        drop.CommandText = $"DROP TABLE IF EXISTS {string.Join(", ", tables.Select(t => $"\"{t.Replace("\"", "\"\"")}\""))} CASCADE";
        await drop.ExecuteNonQueryAsync();
    }
}
