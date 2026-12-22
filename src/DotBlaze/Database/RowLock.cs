using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace DotBlaze;

internal enum RowLock { None, Update, Share }

public sealed partial class Query<T>
{
    RowLock rowLock;

    /// <summary>
    /// Lock the returned rows until the current <see cref="DB.Transaction"/> ends (<c>SELECT ... FOR UPDATE</c>): other
    /// transactions wait before they lock or change them. Rows loaded with With() are not locked. The query always
    /// returns new model instances with the current values, even for rows that were already loaded.
    /// SQLite locks the whole database instead of rows.
    /// </summary>
    public Query<T> LockForUpdate() => WithLock(RowLock.Update);

    /// <summary>
    /// Keep the returned rows from being changed until the current <see cref="DB.Transaction"/> ends; several transactions
    /// can hold a shared lock on the same rows. Not available on Oracle.
    /// </summary>
    public Query<T> SharedLock() => WithLock(RowLock.Share);

    Query<T> WithLock(RowLock mode)
    {
        var query = With(source);
        query.rowLock = mode;
        return query;
    }

    // Applied only when rows are read, so Count() and bulk statements on the same query stay valid SQL.
    IQueryable<T> Locked(IQueryable<T> query)
    {
        if (rowLock == RowLock.None) return query;
        RowLocks.RequireTransaction(db);
        // A tracked instance would be returned with its old values, which defeats the lock.
        foreach (var entry in db.ChangeTracker.Entries<T>().Where(e => e.State != EntityState.Added).ToList())
            entry.State = EntityState.Detached;
        return query.TagWith(RowLocks.Tag(rowLock, db.Model.FindEntityType(typeof(T))!.GetTableName()!));
    }
}

/// <summary>Row locks per database. EF Core has no API for them, so a tagged query's SQL is completed before it runs.</summary>
internal sealed class RowLocks : DbCommandInterceptor
{
    const string TagPrefix = "dotblaze:lock:";

    public static readonly RowLocks Instance = new();

    public static string Tag(RowLock mode, string table) => $"{TagPrefix}{mode}:{table}";

    public static void RequireTransaction(DotBlazeDbContext db)
    {
        if (db.Database.CurrentTransaction is null && System.Transactions.Transaction.Current is null)
            throw new InvalidOperationException("LockForUpdate and SharedLock need a transaction: without one the lock is released as soon as the query ends. Use DB.Transaction(...).");
    }

    /// <summary>The clause at the end of a SELECT; "" for SQL Server (which uses <see cref="TableHint"/>) and SQLite.</summary>
    /// <param name="of">PostgreSQL: lock only this table, as FOR UPDATE is an error on the nullable side of an outer join.</param>
    public static string Suffix(string dialect, RowLock mode, string? of = null) => (dialect, mode) switch
    {
        (_, RowLock.None) or ("sqlite" or "sqlsrv", _) => "",
        ("oracle", RowLock.Share) => throw new NotSupportedException("Oracle has no shared row locks. Use LockForUpdate."),
        ("mysql", RowLock.Share) => " LOCK IN SHARE MODE",
        ("pgsql", _) => (mode == RowLock.Update ? " FOR UPDATE" : " FOR SHARE") + (of is null ? "" : " OF " + of),
        _ => " FOR UPDATE",
    };

    /// <summary>SQL Server's hint after the table name.</summary>
    public static string TableHint(string dialect, RowLock mode) => (dialect, mode) switch
    {
        ("sqlsrv", RowLock.Update) => " WITH (ROWLOCK, UPDLOCK)",
        ("sqlsrv", RowLock.Share) => " WITH (ROWLOCK, HOLDLOCK)",
        _ => "",
    };

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData data, InterceptionResult<DbDataReader> result)
    {
        Rewrite(command, data);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData data, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Rewrite(command, data);
        return ValueTask.FromResult(result);
    }

    static void Rewrite(DbCommand command, CommandEventData data)
    {
        if (data.Context is DotBlazeDbContext db && command.CommandText.StartsWith("--", StringComparison.Ordinal))
            command.CommandText = Apply(command.CommandText, new DatabaseConnection(db).Dialect);
    }

    /// <summary>Adds the lock named in the SQL's leading tag to the SELECT that reads the model's table.</summary>
    internal static string Apply(string sql, string dialect)
    {
        // EF writes tags as "-- tag" lines before the statement.
        var start = 0;
        (RowLock Mode, string Table)? found = null;
        while (start < sql.Length && (char.IsWhiteSpace(sql[start]) || string.CompareOrdinal(sql, start, "--", 0, 2) == 0))
        {
            if (char.IsWhiteSpace(sql[start])) { start++; continue; }
            var end = sql.IndexOf('\n', start);
            if (end < 0) return sql;
            var line = sql[(start + 2)..end].Trim();
            if (line.StartsWith(TagPrefix, StringComparison.Ordinal) && line[TagPrefix.Length..].Split(':', 2) is [var mode, var table])
                found = (Enum.Parse<RowLock>(mode), table);
            start = end + 1;
        }
        if (found is not { } target || dialect == "sqlite") return sql;

        // With Take() and With() together, EF reads the model's rows in a subquery: the lock belongs in that one.
        var scanner = new SqlScanner(sql, dialect);
        var stop = sql.Length;
        var nested = false;
        int from, name;
        while (true)
        {
            from = scanner.Find("FROM", start, stop);
            name = from < 0 ? -1 : scanner.SkipSpace(from + 4);
            if (name < 0 || name >= stop) throw Unsupported(target.Table);
            if (sql[name] != '(') break;
            start = name + 1;
            stop = scanner.Skip(name) - 1;
            nested = true;
        }
        var nameEnd = scanner.Identifier(name, out var tableName);
        if (tableName != target.Table) throw Unsupported(target.Table);
        var aliasStart = scanner.SkipSpace(nameEnd);
        if (string.Compare(sql, aliasStart, "AS ", 0, 3, StringComparison.OrdinalIgnoreCase) == 0) aliasStart = scanner.SkipSpace(aliasStart + 3);
        var aliasEnd = scanner.Identifier(aliasStart, out _);
        var alias = sql[aliasStart..aliasEnd];
        while (stop > aliasEnd && (char.IsWhiteSpace(sql[stop - 1]) || sql[stop - 1] == ';')) stop--;

        if (dialect == "sqlsrv") return sql.Insert(aliasEnd, TableHint(dialect, target.Mode));
        var suffix = Suffix(dialect, target.Mode, alias);
        if (dialect != "oracle") return sql.Insert(stop, suffix);

        // Oracle refuses FOR UPDATE in a subquery and together with FETCH, so a limited query locks the rows by ROWID.
        if (nested) throw new NotSupportedException("Oracle cannot lock rows in a query that combines Take() or First() with With(). Load the relations afterwards with Load().");
        if (scanner.Find("FETCH", aliasEnd, stop) < 0 && scanner.Find("OFFSET", aliasEnd, stop) < 0) return sql.Insert(stop, suffix);
        var source = sql[from..aliasEnd];
        var order = scanner.Find("ORDER", aliasEnd, stop);
        var page = scanner.Find("OFFSET", aliasEnd, stop) is >= 0 and var offset ? offset : scanner.Find("FETCH", aliasEnd, stop);
        return OracleLimited(sql[..aliasEnd], alias, $"SELECT {alias}.ROWID {source}{sql[aliasEnd..stop]}", order < 0 ? "" : " " + sql[order..page].Trim());
    }

    /// <summary>Locks the rows a limited query selects: <c>... WHERE ROWID IN (limited query) ORDER BY ... FOR UPDATE</c>.</summary>
    static string OracleLimited(string select, string alias, string rowIds, string orderBy) =>
        $"{select} WHERE {alias}.ROWID IN ({rowIds}){orderBy} FOR UPDATE";

    static NotSupportedException Unsupported(string table) =>
        new($"The rows of '{table}' cannot be locked in this query. Lock them with a simpler query first.");

    /// <summary>Finds keywords outside parentheses, strings, quoted names, and comments.</summary>
    readonly struct SqlScanner(string sql, string dialect)
    {
        public int Find(string keyword, int start, int end)
        {
            for (var i = start; i < end;)
            {
                if (char.IsLetter(sql[i]) || sql[i] == '_')
                {
                    var word = Word(i);
                    if (word - i == keyword.Length && string.Compare(sql, i, keyword, 0, keyword.Length, StringComparison.OrdinalIgnoreCase) == 0) return i;
                    i = word;
                }
                else i = Skip(i);
            }
            return -1;
        }

        public int SkipSpace(int i)
        {
            while (i < sql.Length && char.IsWhiteSpace(sql[i])) i++;
            return i;
        }

        int Word(int i)
        {
            while (i < sql.Length && (char.IsLetterOrDigit(sql[i]) || sql[i] is '_' or '$')) i++;
            return i;
        }

        /// <summary>The position after the character at <paramref name="i"/>, or after the whole group, string, or quoted name it opens.</summary>
        public int Skip(int i)
        {
            switch (sql[i])
            {
                case '(':
                    for (i++; i < sql.Length && sql[i] != ')';) i = Skip(i);
                    return i + 1;
                case '\'' or '"' or '`': return Quoted(i, sql[i]);
                case '[' when dialect == "sqlsrv": return Quoted(i, ']');
                case '-' when i + 1 < sql.Length && sql[i + 1] == '-':
                    var line = sql.IndexOf('\n', i);
                    return line < 0 ? sql.Length : line + 1;
                default: return i + 1;
            }
        }

        // A doubled quote is an escaped one; MySQL also escapes with a backslash inside strings.
        int Quoted(int i, char close)
        {
            for (i++; i < sql.Length; i++)
            {
                if (sql[i] == '\\' && close == '\'' && dialect == "mysql") i++;
                else if (sql[i] == close && (i + 1 >= sql.Length || sql[i + 1] != close)) return i + 1;
                else if (sql[i] == close) i++;
            }
            return sql.Length;
        }

        /// <summary>Reads "schema"."table" or an alias; <paramref name="name"/> is its last part without quotes.</summary>
        public int Identifier(int i, out string name)
        {
            while (true)
            {
                var end = i < sql.Length && sql[i] is '"' or '`' or '[' ? Skip(i) : Word(i);
                name = sql[i..end];
                if (name.Length > 1 && name[0] is '"' or '`' or '[') name = name[1..^1].Replace($"{name[^1]}{name[^1]}", $"{name[^1]}");
                if (end >= sql.Length || sql[end] != '.') return end;
                i = end + 1;
            }
        }
    }
}
