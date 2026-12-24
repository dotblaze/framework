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
    /// <summary>A raw SQL expression for Select, OrderBy, or GroupBy (not quoted, not escaped): <c>DB.Raw("COUNT(*) AS total")</c>.</summary>
    public static RawExpression Raw(string sql) => new(sql);
    public static Task Transaction(Func<Task> work) => Connection().Transaction(work);

    /// <summary>
    /// Run <paramref name="callback"/> once the current <see cref="Transaction"/> commits (never if it rolls back),
    /// or right away when there is no transaction.
    /// </summary>
    public static Task AfterCommit(Func<Task> callback, string? connection = null) => Connection(connection).AfterCommit(callback);
}

public sealed class DatabaseConnection(DotBlazeDbContext db)
{
    public DotBlazeDbContext Context => db;
    bool write;

    /// <summary>
    /// Also read from the write server, when the connection has separate read servers: they can be a moment behind.
    /// <c>DB.Connection().OnWriteConnection().Table("orders")...</c>
    /// </summary>
    public DatabaseConnection OnWriteConnection() => new(db) { write = true };

    // The connection for a statement: a read server for a SELECT, unless it must see changes made in this scope.
    async Task<(DbConnection Connection, bool Replica)> Open(string sql)
    {
        if (db.Replica is { } replica)
        {
            if (!ReadReplicaRouting.IsRead(sql)) replica.Written = true;
            else if (!write && replica.Usable && !db.InTransaction && await replica.Open() is { } connection) return (connection, true);
        }
        await db.Database.OpenConnectionAsync();
        return (db.Database.GetDbConnection(), false);
    }

    Task Close((DbConnection Connection, bool Replica) opened) => opened.Replica ? opened.Connection.CloseAsync() : db.Database.CloseConnectionAsync();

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

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IDbContextTransaction, List<Func<Task>>> afterCommit = new();

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IDbContextTransaction, List<Func<Task>>> rollback = new();

    /// <summary>Register cleanup of external resources for an explicit rollback of a DotBlaze transaction.</summary>
    public void OnRollback(Func<Task> cleanup)
    {
        if (db.Database.CurrentTransaction is { } tx && rollback.TryGetValue(tx, out var actions)) actions.Add(cleanup);
    }

    /// <summary>Commits on success, rolls back on exception. Nested transactions join the outer one.</summary>
    public async Task Transaction(Func<Task> work)
    {
        if (db.Database.CurrentTransaction is not null) { await work(); return; }

        List<Func<Task>> callbacks;
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            callbacks = afterCommit.GetValue(transaction, _ => []);
            try
            {
                var cleanup = rollback.GetValue(transaction, _ => []);
                try { await work(); }
                catch (Exception original)
                {
                    await transaction.RollbackAsync();
                    foreach (var action in cleanup.AsEnumerable().Reverse())
                    {
                        try { await action(); }
                        catch (Exception failure) { original.Data[Guid.NewGuid()] = failure; }
                    }
                    throw;
                }
                // An ambiguous commit failure cannot safely trigger file deletion.
                await transaction.CommitAsync();
            }
            finally { afterCommit.Remove(transaction); rollback.Remove(transaction); }
        }
        foreach (var callback in callbacks) await callback();
    }

    /// <summary>Run after the current <see cref="Transaction"/> commits; right away without one.</summary>
    public Task AfterCommit(Func<Task> callback)
    {
        if (db.Database.CurrentTransaction is { } transaction && afterCommit.TryGetValue(transaction, out var callbacks))
        {
            callbacks.Add(callback);
            return Task.CompletedTask;
        }
        return callback();
    }

    /// <summary>"sqlite", "pgsql", "mysql", "sqlsrv", or "oracle".</summary>
    public string Dialect { get; } = db.Database.ProviderName switch
    {
        { } p when p.Contains("Npgsql") => "pgsql",
        { } p when p.Contains("MySql", StringComparison.OrdinalIgnoreCase) => "mysql",
        { } p when p.Contains("SqlServer") => "sqlsrv",
        { } p when p.Contains("Oracle") => "oracle",
        _ => "sqlite",
    };

    /// <summary>Quotes "column", "table.column", "table.*", and "column as alias".</summary>
    internal string Quote(string identifier) => Quote(identifier, table: false);

    internal string Quote(string identifier, bool table)
    {
        var alias = System.Text.RegularExpressions.Regex.Match(identifier, @"^(.+?)\s+as\s+(\S+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (alias.Success) return Quote(alias.Groups[1].Value) + (table && Dialect == "oracle" ? " " : " AS ") + QuotePart(alias.Groups[2].Value);
        return string.Join(".", identifier.Trim().Split('.').Select(QuotePart));
    }

    string QuotePart(string part) => part == "*" ? "*" : db.GetService<ISqlGenerationHelper>().DelimitIdentifier(part);

    /// <summary>Columns of a table stored as large objects (Oracle CLOB/NCLOB), which plain <c>=</c> cannot compare. Empty elsewhere.</summary>
    internal async Task<HashSet<string>> LobColumns(string table)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Dialect != "oracle") return columns;
        await Read("SELECT column_name FROM user_tab_columns WHERE table_name = {0} AND data_type IN ('CLOB', 'NCLOB')", [table],
            reader => columns.Add(reader.GetString(0)));
        return columns;
    }

    internal async Task<object?> Scalar(string sql, object?[] bindings)
    {
        bindings = await DeferredVector.Resolve(bindings);
        var opened = await Open(sql);
        try
        {
            await using var command = Command(sql, bindings, opened.Connection);
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var value = await command.ExecuteScalarAsync();
            Executed(command, started);
            return value is DBNull ? null : value;
        }
        finally { await Close(opened); }
    }

    /// <summary>Read rows; the callback returns false to stop.</summary>
    internal async Task Read(string sql, object?[] bindings, Func<DbDataReader, bool> row)
    {
        bindings = await DeferredVector.Resolve(bindings);
        var opened = await Open(sql);
        try
        {
            await using var command = Command(sql, bindings, opened.Connection);
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            await using (var reader = await command.ExecuteReaderAsync())
                while (await reader.ReadAsync() && row(reader)) { }
            Executed(command, started);
        }
        finally { await Close(opened); }
    }

    /// <summary>Column names of a result set, read from the reader schema (works even when no rows match).</summary>
    internal async Task<List<string>> ColumnNames(string sql)
    {
        var opened = await Open(sql);
        try
        {
            await using var command = Command(sql, [], opened.Connection);
            await using var reader = await command.ExecuteReaderAsync();
            return Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToList();
        }
        finally { await Close(opened); }
    }

    internal async Task<int> Execute(string sql, object?[] bindings)
    {
        bindings = await DeferredVector.Resolve(bindings);
        var opened = await Open(sql);
        try
        {
            await using var command = Command(sql, bindings, opened.Connection);
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var affected = await command.ExecuteNonQueryAsync();
            Executed(command, started);
            return affected;
        }
        finally { await Close(opened); }
    }

    internal async Task<long> InsertGetId(string sql, object?[] bindings, string column)
    {
        var opened = await Open(sql);
        try
        {
            await using var command = Command(sql, bindings, opened.Connection);
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var id = await db.Driver.InsertGetId(command, column);
            Executed(command, started);
            return id;
        }
        finally { await Close(opened); }
    }

    // Commands run here bypass EF Core's interceptors, so they emit QueryExecuted themselves.
    void Executed(DbCommand command, long started) =>
        Instrumentation.Emit(() => new QueryExecuted(command.CommandText,
            [.. command.Parameters.Cast<DbParameter>().Select(p => new KeyValuePair<string, object?>(p.ParameterName, p.Value is DBNull ? null : p.Value))],
            System.Diagnostics.Stopwatch.GetElapsedTime(started), db.ConnectionName));

    DbCommand Command(string sql, object?[] bindings, DbConnection connection)
    {
        var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        db.Driver.ConfigureCommand(command);
        var helper = db.GetService<ISqlGenerationHelper>();
        var text = sql;
        for (var i = 0; i < bindings.Length; i++)
        {
            var p = command.CreateParameter();
            p.ParameterName = helper.GenerateParameterName($"p{i}");
            // SQLite has no decimal type: a decimal parameter would be sent as text and compared as text.
            // A float[] (embedding) is a real[] on PostgreSQL, cast to vector on assignment; elsewhere vectors are JSON text.
            p.Value = bindings[i] switch
            {
                decimal d when Dialect == "sqlite" => (double)d,
                bool b when Dialect == "oracle" => b ? 1 : 0,
                float[] vector when Dialect != "pgsql" => VectorMath.ToLiteral(vector),
                _ => bindings[i] ?? DBNull.Value,
            };
            command.Parameters.Add(p);
            text = text.Replace($"{{{i}}}", helper.GenerateParameterNamePlaceholder($"p{i}"));
        }
        command.CommandText = text;
        return command;
    }
}

