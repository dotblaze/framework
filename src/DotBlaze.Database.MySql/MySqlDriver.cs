using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Configuration;
using MySql.Data.MySqlClient;
using MySql.EntityFrameworkCore.Metadata;

namespace DotBlaze.Drivers;

/// <summary>MySQL driver ("mysql") on the official Oracle EF Core provider (Pomelo has no EF Core 10 release).</summary>
public sealed class MySqlDriver : IDatabaseDriver
{
    public void Configure(DbContextOptionsBuilder options, IConfigurationSection connection, string contentRoot)
    {
        var cs = connection["connection_string"] ?? new MySqlConnectionStringBuilder
        {
            Server = connection["host"] ?? "127.0.0.1",
            Port = uint.Parse(connection["port"] ?? "3306"),
            Database = connection["database"],
            UserID = connection["username"],
            Password = connection["password"],
        }.ConnectionString;
        options.UseMySQL(cs);
    }

    public void Identity(AddColumnOperation column) =>
        column.AddAnnotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn);

    public async Task DropAllTables(DbConnection connection)
    {
        await Run(connection, "SET FOREIGN_KEY_CHECKS = 0");
        try
        {
            var tables = new List<string>();
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT table_name FROM information_schema.tables WHERE table_schema = DATABASE() AND table_type = 'BASE TABLE'";
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync()) tables.Add(reader.GetString(0));
            }
            foreach (var table in tables) await Run(connection, $"DROP TABLE `{table.Replace("`", "``")}`");
        }
        finally { await Run(connection, "SET FOREIGN_KEY_CHECKS = 1"); }
    }

    public IEnumerable<string> ChangeColumn(ColumnChange c)
    {
        yield return $"ALTER TABLE {c.Quote(c.Table)} MODIFY COLUMN {c.Quote(c.Column)} {c.Type} {(c.Nullable ? "NULL" : "NOT NULL")}" +
            (c.AutoIncrement ? " AUTO_INCREMENT" : c.Default is null ? "" : $" DEFAULT {c.Default}");
    }

    public string DropIndex(string table, string index) => $"DROP INDEX {index} ON {table}";

    // MySQL 8.0.19+ also accepts DROP CONSTRAINT; this works on every version.
    public string DropForeignKey(string table, string constraint) => $"ALTER TABLE {table} DROP FOREIGN KEY {constraint}";

    static async Task Run(DbConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
