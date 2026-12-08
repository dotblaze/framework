using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Configuration;
using Oracle.EntityFrameworkCore;
using Oracle.EntityFrameworkCore.Metadata;
using Oracle.ManagedDataAccess.Client;
using Oracle.ManagedDataAccess.Types;

namespace DotBlaze.Drivers;

/// <summary>Oracle Database 19c or newer driver ("oracle").</summary>
public sealed class OracleDriver : IDatabaseDriver
{
    public void Configure(DbContextOptionsBuilder options, IConfigurationSection connection, string contentRoot)
    {
        var cs = connection["connection_string"] ?? new OracleConnectionStringBuilder
        {
            DataSource = $"{connection["host"] ?? "127.0.0.1"}:{connection["port"] ?? "1521"}/{connection["database"] ?? "FREEPDB1"}",
            UserID = connection["username"],
            Password = connection["password"],
        }.ConnectionString;
        options.UseOracle(cs, oracle => oracle.UseOracleSQLCompatibility(OracleSQLCompatibility.DatabaseVersion19));
    }

    public void Identity(AddColumnOperation column) =>
        column.AddAnnotation("Oracle:ValueGenerationStrategy", OracleValueGenerationStrategy.IdentityColumn);

    public void ConfigureColumn(AddColumnOperation column)
    {
        if (column.ClrType == typeof(string) && column.MaxLength is null) column.ColumnType = "NCLOB";
    }

    public void ConfigureCommand(DbCommand command) => ((OracleCommand)command).BindByName = true;

    public async Task<long> InsertGetId(DbCommand command, string column)
    {
        var id = new OracleParameter("dotblaze_id", OracleDbType.Decimal) { Direction = ParameterDirection.Output };
        command.Parameters.Add(id);
        command.CommandText += $" RETURNING {column} INTO :dotblaze_id";
        await command.ExecuteNonQueryAsync();
        return decimal.ToInt64(((OracleDecimal)id.Value).Value);
    }

    public string DropTableIfExists(string quotedTable) =>
        $"BEGIN EXECUTE IMMEDIATE 'DROP TABLE {quotedTable.Replace("'", "''")}'; EXCEPTION WHEN OTHERS THEN IF SQLCODE != -942 THEN RAISE; END IF; END;";

    public async Task DropAllTables(DbConnection connection)
    {
        var tables = new List<string>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT table_name FROM user_tables WHERE nested = 'NO' AND secondary = 'N'";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) tables.Add(reader.GetString(0));
        }
        foreach (var table in tables)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"DROP TABLE \"{table.Replace("\"", "\"\"")}\" CASCADE CONSTRAINTS PURGE";
            await command.ExecuteNonQueryAsync();
        }
    }
}
