using System.Data.Common;
using System.Text;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace DotBlaze;

/// <summary>Raw queries, table query builder, and transactions. Binding placeholders: {0}, {1}, ...</summary>
public static class DB
{
    public static DatabaseConnection Connection(string? name = null) => new(Facade.Resolve<DatabaseManager>().Context(name));

    public static Task<List<T>> Select<T>(string sql, params object?[] bindings) where T : new() => Connection().Select<T>(sql, bindings);
    public static Task<List<Dictionary<string, object?>>> Select(string sql, params object?[] bindings) => Connection().Select(sql, bindings);
    public static Task<int> Statement(string sql, params object?[] bindings) => Connection().Statement(sql, bindings);
    public static TableQuery Table(string table) => Connection().Table(table);
    public static Task Transaction(Func<Task> work) => Connection().Transaction(work);
}

public sealed class DatabaseConnection(DotBlazeDbContext db)
{
    public DotBlazeDbContext Context => db;

    public async Task<List<T>> Select<T>(string sql, params object?[] bindings) where T : new()
    {
        var props = typeof(T).GetProperties().Where(p => p.SetMethod is not null)
            .ToDictionary(p => Naming.Normalize(p.Name));
        var result = new List<T>();
        await Read(sql, bindings, reader =>
        {
            var item = new T();
            for (var i = 0; i < reader.FieldCount; i++)
                if (props.TryGetValue(Naming.Normalize(reader.GetName(i)), out var prop))
                    prop.SetValue(item, reader.IsDBNull(i) ? null : Values.To(reader.GetValue(i), prop.PropertyType));
            result.Add(item);
            return true;
        });
        return result;
    }

    public async Task<List<Dictionary<string, object?>>> Select(string sql, params object?[] bindings)
    {
        var result = new List<Dictionary<string, object?>>();
        await Read(sql, bindings, reader =>
        {
            var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < reader.FieldCount; i++) row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            result.Add(row);
            return true;
        });
        return result;
    }

    public Task<int> Statement(string sql, params object?[] bindings) => db.Database.ExecuteSqlRawAsync(sql, bindings.Select(b => b ?? DBNull.Value));

    public TableQuery Table(string table) => new(this, table);

    /// <summary>Commits on success, rolls back on exception. Nested transactions join the outer one.</summary>
    public async Task Transaction(Func<Task> work)
    {
        if (db.Database.CurrentTransaction is not null) { await work(); return; }

        await using var transaction = await db.Database.BeginTransactionAsync();
        await work();
        await transaction.CommitAsync();
    }

    internal string Quote(string identifier) =>
        string.Join(".", identifier.Split('.').Select(db.GetService<ISqlGenerationHelper>().DelimitIdentifier));

    /// <summary>Read rows; the callback returns false to stop.</summary>
    internal async Task Read(string sql, object?[] bindings, Func<DbDataReader, bool> row)
    {
        await db.Database.OpenConnectionAsync();
        try
        {
            await using var command = Command(sql, bindings);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync() && row(reader)) { }
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    /// <summary>Column names of a result set, read from the reader schema (works even when no rows match).</summary>
    internal async Task<List<string>> ColumnNames(string sql)
    {
        await db.Database.OpenConnectionAsync();
        try
        {
            await using var command = Command(sql, []);
            await using var reader = await command.ExecuteReaderAsync();
            return Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToList();
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    internal async Task<int> Execute(string sql, object?[] bindings)
    {
        await db.Database.OpenConnectionAsync();
        try
        {
            await using var command = Command(sql, bindings);
            return await command.ExecuteNonQueryAsync();
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    DbCommand Command(string sql, object?[] bindings)
    {
        var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        var text = sql;
        for (var i = 0; i < bindings.Length; i++)
        {
            var p = command.CreateParameter();
            p.ParameterName = $"@p{i}";
            p.Value = bindings[i] ?? DBNull.Value;
            command.Parameters.Add(p);
            text = text.Replace($"{{{i}}}", $"@p{i}");
        }
        command.CommandText = text;
        return command;
    }
}

/// <summary>Query builder based on table/column names (DB::table() style). Values are always parameters.</summary>
public sealed class TableQuery(DatabaseConnection connection, string table)
{
    static readonly HashSet<string> Operators = ["=", "!=", "<>", "<", ">", "<=", ">=", "like", "not like"];

    readonly List<(string Sql, object? Value)> wheres = [];
    readonly List<string> orders = [];
    int? limit;

    public TableQuery Where(string column, object? value) => Where(column, value is null ? "is" : "=", value);

    public TableQuery Where(string column, string op, object? value)
    {
        op = op.ToLowerInvariant();
        if (value is null && op is "=" or "is") { wheres.Add(($"{connection.Quote(column)} IS NULL", null)); return this; }
        if (value is null && op is "!=" or "<>") { wheres.Add(($"{connection.Quote(column)} IS NOT NULL", null)); return this; }
        if (!Operators.Contains(op)) throw new ArgumentException($"Operator '{op}' is not allowed.", nameof(op));
        wheres.Add(($"{connection.Quote(column)} {op.ToUpperInvariant()} {{?}}", value));
        return this;
    }

    public TableQuery OrderBy(string column, bool descending = false)
    {
        orders.Add($"{connection.Quote(column)} {(descending ? "DESC" : "ASC")}");
        return this;
    }

    // shortcut: limit is applied while reading (no per-provider LIMIT/TOP), fine for small queries, use Model/EF for large data.
    public TableQuery Limit(int count) { limit = count; return this; }

    public async Task<List<Dictionary<string, object?>>> Get()
    {
        var (sql, bindings) = Build($"SELECT * FROM {connection.Quote(table)}", withOrder: true);
        var rows = new List<Dictionary<string, object?>>();
        await connection.Read(sql, bindings, reader =>
        {
            var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < reader.FieldCount; i++) row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            rows.Add(row);
            return limit is null || rows.Count < limit;
        });
        return rows;
    }

    public async Task<Dictionary<string, object?>?> First() => (await Limit(1).Get()).FirstOrDefault();

    public async Task<long> Count()
    {
        var (sql, bindings) = Build($"SELECT COUNT(*) FROM {connection.Quote(table)}", withOrder: false);
        long count = 0;
        await connection.Read(sql, bindings, reader => { count = Convert.ToInt64(reader.GetValue(0)); return false; });
        return count;
    }

    public async Task<bool> Exists() => await Count() > 0;

    public Task<int> Insert(object values)
    {
        var data = Naming.ToDictionary(values);
        var columns = string.Join(", ", data.Keys.Select(connection.Quote));
        var placeholders = string.Join(", ", data.Keys.Select((_, i) => $"{{{i}}}"));
        return connection.Execute($"INSERT INTO {connection.Quote(table)} ({columns}) VALUES ({placeholders})", [.. data.Values]);
    }

    public Task<int> Update(object values)
    {
        var data = Naming.ToDictionary(values);
        var set = string.Join(", ", data.Keys.Select((k, i) => $"{connection.Quote(k)} = {{{i}}}"));
        var (sql, bindings) = Build($"UPDATE {connection.Quote(table)} SET {set}", withOrder: false, offset: data.Count);
        return connection.Execute(sql, [.. data.Values, .. bindings]);
    }

    public Task<int> Delete()
    {
        var (sql, bindings) = Build($"DELETE FROM {connection.Quote(table)}", withOrder: false);
        return connection.Execute(sql, bindings);
    }

    (string Sql, object?[] Bindings) Build(string head, bool withOrder, int offset = 0)
    {
        var sb = new StringBuilder(head);
        var bindings = new List<object?>();
        for (var i = 0; i < wheres.Count; i++)
        {
            sb.Append(i == 0 ? " WHERE " : " AND ");
            var (clause, value) = wheres[i];
            if (clause.Contains("{?}"))
            {
                sb.Append(clause.Replace("{?}", $"{{{offset + bindings.Count}}}"));
                bindings.Add(value);
            }
            else sb.Append(clause);
        }
        if (withOrder && orders.Count > 0) sb.Append(" ORDER BY ").Append(string.Join(", ", orders));
        return (sb.ToString(), [.. bindings]);
    }
}
