using System.Data.Common;
using System.Globalization;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;

namespace DotBlaze;

/// <summary>
/// Changes that SQLite's ALTER TABLE does not support: a new table is created from the edited CREATE TABLE statement, the rows
/// are copied, and it takes the old table's name (https://sqlite.org/lang_altertable.html#otheralter). Editing the statement
/// keeps everything the change is not about, such as CHECK constraints, collations, and generated columns.
/// </summary>
internal sealed class SqliteRebuild(string table) : MigrationOperation
{
    public IReadOnlyList<AddColumnOperation> Columns { get; init; } = [];
    public IReadOnlyList<string> DropForeignKeys { get; init; } = [];
    public IReadOnlyList<AddForeignKeyOperation> AddForeignKeys { get; init; } = [];

    /// <summary>Run a migration that rebuilds tables, in one transaction.</summary>
    public static async Task Execute(DotBlazeDbContext db, IReadOnlyList<MigrationOperation> operations)
    {
        await db.Database.OpenConnectionAsync();
        try
        {
            var connection = db.Database.GetDbConnection();
            var foreignKeys = await Scalar(connection, null, "PRAGMA foreign_keys");
            await Run(connection, null, "PRAGMA foreign_keys = OFF");
            // With foreign keys on, dropping the old table deletes its rows, which cascades to other tables.
            // SQLite ignores the pragma inside a transaction, so check that it worked.
            if (await Scalar(connection, null, "PRAGMA foreign_keys") != 0)
                throw new InvalidOperationException("SQLite cannot change a table inside a transaction. Run the migration outside of it.");
            try
            {
                // Renames must not touch the other tables, views, and triggers that mention the table by its (unchanged) name.
                await Run(connection, null, "PRAGMA legacy_alter_table = ON");
                await using var transaction = await db.Database.BeginTransactionAsync();
                var raw = transaction.GetDbTransaction();
                var broken = await BrokenKeys(connection, raw);
                var pending = new List<MigrationOperation>();
                async Task Flush()
                {
                    if (pending.Count == 0) return;
                    var commands = db.GetService<IMigrationsSqlGenerator>().Generate(pending);
                    pending.Clear();
                    await db.GetService<IMigrationCommandExecutor>().ExecuteNonQueryAsync(commands, db.GetService<IRelationalConnection>());
                }
                foreach (var operation in operations)
                {
                    if (operation is not SqliteRebuild rebuild) { pending.Add(operation); continue; }
                    await Flush();
                    await rebuild.Apply(db, connection, raw);
                }
                await Flush();
                if ((await BrokenKeys(connection, raw)).Except(broken).FirstOrDefault() is { } key)
                    throw new InvalidOperationException($"The migration leaves rows without the parent they refer to ({key}). Nothing was changed.");
                await transaction.CommitAsync();
            }
            finally
            {
                await Run(connection, null, "PRAGMA legacy_alter_table = OFF");
                if (foreignKeys != 0) await Run(connection, null, "PRAGMA foreign_keys = ON");
            }
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    async Task Apply(DotBlazeDbContext db, DbConnection connection, DbTransaction transaction)
    {
        var objects = await Rows(connection, transaction, $"SELECT type, sql FROM sqlite_master WHERE tbl_name = {Literal(table)} COLLATE NOCASE AND sql IS NOT NULL");
        var create = objects.FirstOrDefault(o => o[0] == "table")?[1] ?? throw new InvalidOperationException($"Table '{table}' does not exist.");
        var statement = SqliteCreateTable.Parse(create);

        foreach (var name in DropForeignKeys)
            if (statement.Definitions.RemoveAll(d => d.IsForeignKey(name)) == 0)
                throw new InvalidOperationException($"Foreign key '{name}' does not exist on table '{table}'.");

        foreach (var column in Columns)
        {
            var index = statement.Definitions.FindIndex(d => d.IsColumn(column.Name));
            if (index < 0) throw new InvalidOperationException($"Column '{column.Name}' does not exist on table '{table}'.");
            var old = statement.Definitions[index];
            // INTEGER is 64-bit on SQLite: Increments and Id are the same column.
            if (column["Sqlite:Autoincrement"] is true && old.Has("PRIMARY")) continue;
            if (new[] { "PRIMARY", "REFERENCES", "UNIQUE", "CHECK", "GENERATED", "AS" }.FirstOrDefault(old.Has) is { } constraint)
                throw new NotSupportedException($"Column '{table}.{column.Name}' has a {constraint} constraint in its own definition, which changing the column would remove.");
            // The provider's own definition of the column, exactly as in Schema.Create.
            var sql = db.GetService<IMigrationsSqlGenerator>().Generate([new CreateTableOperation { Name = table, Columns = { column } }])[0].CommandText;
            statement.Definitions[index] = SqliteCreateTable.Parse(sql).Definitions[0];
        }

        foreach (var key in AddForeignKeys)
            statement.Definitions.Add(SqliteCreateTable.Definition.Parse(
                $"CONSTRAINT {Quote(key.Name)} FOREIGN KEY ({Quote(key.Columns[0])}) REFERENCES {Quote(key.PrincipalTable)} ({Quote(key.PrincipalColumns![0])})" +
                key.OnDelete switch { ReferentialAction.Cascade => " ON DELETE CASCADE", ReferentialAction.SetNull => " ON DELETE SET NULL", _ => "" }));

        var temporary = "dotblaze_new_" + table;
        // Generated columns are not listed by table_info, and cannot be copied.
        var columns = string.Join(", ", (await Rows(connection, transaction, $"SELECT name FROM pragma_table_info({Literal(table)})")).Select(r => Quote(r[0]!)));
        var hasSequence = await Scalar(connection, transaction, "SELECT COUNT(*) FROM sqlite_master WHERE name = 'sqlite_sequence'") > 0;
        var sequence = hasSequence ? (await Rows(connection, transaction, $"SELECT seq FROM sqlite_sequence WHERE name = {Literal(table)} COLLATE NOCASE")).FirstOrDefault()?[0] : null;

        await Run(connection, transaction, statement.ToSql(Quote(temporary)));
        await Run(connection, transaction, $"INSERT INTO {Quote(temporary)} ({columns}) SELECT {columns} FROM {Quote(table)}");
        await Run(connection, transaction, $"DROP TABLE {Quote(table)}");
        await Run(connection, transaction, $"ALTER TABLE {Quote(temporary)} RENAME TO {Quote(table)}");
        if (sequence is not null)
        {
            // IDs of deleted rows are not used again.
            await Run(connection, transaction, $"DELETE FROM sqlite_sequence WHERE name = {Literal(table)} COLLATE NOCASE");
            await Run(connection, transaction, $"INSERT INTO sqlite_sequence (name, seq) VALUES ({Literal(table)}, {long.Parse(sequence, CultureInfo.InvariantCulture)})");
        }
        foreach (var o in objects.Where(o => o[0] is "index" or "trigger")) await Run(connection, transaction, o[1]!);
    }

    static async Task<List<string>> BrokenKeys(DbConnection connection, DbTransaction transaction) =>
        (await Rows(connection, transaction, "PRAGMA foreign_key_check")).Select(r => $"table {r[0]}, row {r[1]}, parent {r[2]}").ToList();

    static string Quote(string name) => $"\"{name.Replace("\"", "\"\"")}\"";
    static string Literal(string value) => $"'{value.Replace("'", "''")}'";

    static DbCommand Command(DbConnection connection, DbTransaction? transaction, string sql)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        return command;
    }

    static async Task Run(DbConnection connection, DbTransaction? transaction, string sql)
    {
        await using var command = Command(connection, transaction, sql);
        await command.ExecuteNonQueryAsync();
    }

    static async Task<long> Scalar(DbConnection connection, DbTransaction? transaction, string sql)
    {
        await using var command = Command(connection, transaction, sql);
        return Convert.ToInt64(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }

    static async Task<List<string?[]>> Rows(DbConnection connection, DbTransaction transaction, string sql)
    {
        await using var command = Command(connection, transaction, sql);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string?[]>();
        while (await reader.ReadAsync())
            rows.Add([.. Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? null : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture))]);
        return rows;
    }
}

/// <summary>A CREATE TABLE statement split into its column and constraint definitions.</summary>
internal sealed class SqliteCreateTable(List<SqliteCreateTable.Definition> definitions, string options)
{
    public List<Definition> Definitions => definitions;

    public string ToSql(string quotedName) => $"CREATE TABLE {quotedName} (\n    {string.Join(",\n    ", definitions.Select(d => d.Sql))}\n){options}";

    public static SqliteCreateTable Parse(string sql)
    {
        var tokens = Tokens(sql).ToList();
        var open = tokens.IndexOf("(");
        if (open < 0 || tokens.Take(open).Contains("VIRTUAL", StringComparer.OrdinalIgnoreCase))
            throw new NotSupportedException("SQLite can only change ordinary tables, not virtual ones.");
        var definitions = new List<Definition>();
        var current = new List<string>();
        var depth = 1;
        var i = open + 1;
        for (; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token == "(") depth++;
            else if (token == ")" && --depth == 0) break;
            if (token == "," && depth == 1) { definitions.Add(new(current)); current = []; }
            else current.Add(token);
        }
        definitions.Add(new(current));
        return new(definitions, string.Concat(tokens.Skip(i + 1)).TrimEnd(' ', ';', '\n', '\r', '\t') is { Length: > 0 } rest ? " " + rest.TrimStart() : "");
    }

    internal sealed class Definition(List<string> tokens)
    {
        readonly List<string> words = tokens.Where(t => !string.IsNullOrWhiteSpace(t)).ToList();

        public static Definition Parse(string sql) => new(Tokens(sql).ToList());
        public string Sql => string.Concat(tokens).Trim();

        public bool IsColumn(string name) => !IsTableConstraint && Same(words[0], name);

        public bool IsForeignKey(string name) => words.Count > 2 && Is(words[0], "CONSTRAINT") && Same(words[1], name) && Is(words[2], "FOREIGN");

        bool IsTableConstraint => new[] { "CONSTRAINT", "PRIMARY", "UNIQUE", "CHECK", "FOREIGN" }.Any(k => Is(words[0], k));

        /// <summary>The keyword appears outside parentheses, after the column's name.</summary>
        public bool Has(string keyword)
        {
            var depth = 0;
            foreach (var word in words.Skip(1))
            {
                if (word == "(") depth++;
                else if (word == ")") depth--;
                else if (depth == 0 && Is(word, keyword)) return true;
            }
            return false;
        }

        static bool Is(string word, string keyword) => word.Equals(keyword, StringComparison.OrdinalIgnoreCase);
        static bool Same(string identifier, string name) => Unquote(identifier).Equals(name, StringComparison.OrdinalIgnoreCase);

        static string Unquote(string word) => word[0] switch
        {
            '[' => word[1..^1],
            '"' or '`' or '\'' => word[1..^1].Replace(new string(word[0], 2), word[..1]),
            _ => word,
        };
    }

    // Quoted parts are one token, so their commas and parentheses do not count. Comments become a space.
    static IEnumerable<string> Tokens(string sql)
    {
        for (var i = 0; i < sql.Length;)
        {
            var start = i;
            var c = sql[i];
            if (c is '"' or '\'' or '`' or '[')
            {
                var close = c == '[' ? ']' : c;
                for (i++; i < sql.Length; i++)
                {
                    if (sql[i] != close) continue;
                    if (c == '[' || i + 1 >= sql.Length || sql[i + 1] != close) break;
                    i++;   // a doubled quote is part of the text
                }
                i++;
            }
            else if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
            {
                i = sql.IndexOf('\n', i) is >= 0 and var end ? end + 1 : sql.Length;
                yield return " ";
                continue;
            }
            else if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                i = sql.IndexOf("*/", i + 2, StringComparison.Ordinal) is >= 0 and var end ? end + 2 : sql.Length;
                yield return " ";
                continue;
            }
            else if (char.IsLetterOrDigit(c) || c == '_') { while (i < sql.Length && (char.IsLetterOrDigit(sql[i]) || sql[i] is '_' or '$')) i++; }
            else i++;
            yield return sql[start..Math.Min(i, sql.Length)];
        }
    }
}
