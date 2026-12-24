using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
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
        // A date column is DATE, so models can read it as DateOnly or DateTime as on the other databases.
        if (column.ClrType == typeof(DateOnly)) column.ColumnType = "DATE";
        if (column.ClrType != typeof(string)) return;
        if (column.MaxLength is null) column.ColumnType = "NCLOB";
        // Oracle stores '' as NULL, so a NOT NULL string column could never hold an empty string.
        // Primary key columns stay NOT NULL: the key constraint enforces it.
        column.IsNullable = true;
    }

    /// <summary>Oracle reads an empty string back as NULL: non-nullable string properties read it as "" again.</summary>
    public void ConfigureModel(ModelBuilder builder)
    {
        foreach (var entity in builder.Model.GetEntityTypes())
            foreach (var property in entity.GetProperties())
            {
                if (property.ClrType != typeof(string) || property.IsKey()) continue;
                if (!property.IsNullable)
                {
                    // Nullable in the model so EF checks for NULL before reading the column.
                    property.IsNullable = true;
                    if (property.GetValueConverter() is null) property.SetValueConverter(EmptyString);
                }
            }
    }

#pragma warning disable EF1001   // the convertsNulls constructor is public but marked internal
    static readonly ValueConverter<string, string> EmptyString = new(v => v, v => v ?? "", convertsNulls: true);
#pragma warning restore EF1001

    public void ConfigureCommand(DbCommand command) => ((OracleCommand)command).BindByName = true;

    public async Task<long> InsertGetId(DbCommand command, string column)
    {
        var id = new OracleParameter("dotblaze_id", OracleDbType.Decimal) { Direction = ParameterDirection.Output };
        command.Parameters.Add(id);
        command.CommandText += $" RETURNING {column} INTO :dotblaze_id";
        await command.ExecuteNonQueryAsync();
        return decimal.ToInt64(((OracleDecimal)id.Value).Value);
    }

    public IEnumerable<string> ChangeColumn(ColumnChange c)
    {
        var (table, column) = (c.Quote(c.Table), c.Quote(c.Column));
        var defaultSql = c.AutoIncrement ? "" : $" DEFAULT {c.Default ?? "NULL"}";
        static string Literal(string value) => $"'{value.Replace("'", "''")}'";
        string Execute(string sql) => $"EXECUTE IMMEDIATE {Literal(sql)};";

        // Oracle cannot turn a string column into a large object (ORA-22858): copy it to a new column that takes its name.
        var temporary = c.Quote("dotblaze_new");
        var change = c.Type is "NCLOB" or "CLOB" or "BLOB"
            ? $"""
              IF kind = '{c.Type}' THEN {Execute($"ALTER TABLE {table} MODIFY ({column}{defaultSql})")}
              ELSE
                {Execute($"ALTER TABLE {table} ADD ({temporary} {c.Type}{defaultSql})")}
                {Execute($"UPDATE {table} SET {temporary} = {column}")}
                {Execute($"ALTER TABLE {table} DROP COLUMN {column}")}
                {Execute($"ALTER TABLE {table} RENAME COLUMN {temporary} TO {column}")}
              END IF;
              """
            : Execute($"ALTER TABLE {table} MODIFY ({column} {c.Type}{defaultSql})");
        // Setting NULL or NOT NULL on a column that already has it is an error (ORA-01451, ORA-01442).
        var where = $"table_name = {Literal(c.Table)} AND column_name = {Literal(c.Column)}";
        yield return $"""
            DECLARE kind VARCHAR2(128); required VARCHAR2(1);
            BEGIN
              SELECT data_type INTO kind FROM user_tab_columns WHERE {where};
              {change}
              SELECT nullable INTO required FROM user_tab_columns WHERE {where};
              IF required = '{(c.Nullable ? "N" : "Y")}' THEN {Execute($"ALTER TABLE {table} MODIFY ({column} {(c.Nullable ? "NULL" : "NOT NULL")})")} END IF;
            END;
            """;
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
