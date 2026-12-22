using System.Collections;
using System.Text;
using System.Text.Json;

namespace DotBlaze;

/// <summary>A raw SQL fragment (<see cref="DB.Raw"/>): used as is, never quoted.</summary>
public sealed record RawExpression(string Sql)
{
    public override string ToString() => Sql;
}

/// <summary>
/// Query builder based on table and column names, like Laravel's <c>DB::table()</c>. Values are always sent as
/// parameters; column names are quoted for the connection's database.
/// </summary>
public sealed class TableQuery
{
    static readonly HashSet<string> Operators = ["=", "!=", "<>", "<", ">", "<=", ">=", "like", "not like"];
    const char Marker = '\u0001';   // a binding position inside a clause

    readonly DatabaseConnection connection;
    readonly string table;
    readonly List<string> columns = [];
    readonly List<object?> columnBindings = [];
    readonly List<string> joins = [];
    readonly List<(string Boolean, string Sql, List<object?> Values)> wheres = [];
    readonly List<string> groups = [];
    readonly List<(string Boolean, string Sql, List<object?> Values)> havings = [];
    readonly List<string> orders = [];
    readonly List<object?> orderBindings = [];
    bool distinct;
    RowLock rowLock;
    int? limit, offset;

    internal TableQuery(DatabaseConnection connection, string table)
    {
        this.connection = connection;
        this.table = table;
    }

    string Q(string identifier) => connection.Quote(identifier);
    string Table(string identifier) => connection.Quote(identifier, table: true);
    string Column(object column) => column is RawExpression raw ? raw.Sql : Q(column.ToString()!);

    // ---- select ----

    /// <summary>Columns to select: "title", "posts.*", "title as heading", or <see cref="DB.Raw"/>.</summary>
    public TableQuery Select(params object[] select) { ClearColumns(); columns.AddRange(select.Select(Column)); return this; }
    public TableQuery AddSelect(params object[] select) { columns.AddRange(select.Select(Column)); return this; }
    public TableQuery Distinct() { distinct = true; return this; }

    // ---- joins ----

    public TableQuery Join(string other, string first, string op, string second) => AddJoin("INNER JOIN", other, first, op, second);
    public TableQuery LeftJoin(string other, string first, string op, string second) => AddJoin("LEFT JOIN", other, first, op, second);
    public TableQuery RightJoin(string other, string first, string op, string second) => AddJoin("RIGHT JOIN", other, first, op, second);
    public TableQuery CrossJoin(string other) { joins.Add($"CROSS JOIN {Table(other)}"); return this; }

    TableQuery AddJoin(string type, string other, string first, string op, string second)
    {
        joins.Add($"{type} {Table(other)} ON {Q(first)} {CheckOperator(op)} {Q(second)}");
        return this;
    }

    // ---- where ----

    public TableQuery Where(string column, object? value) => Where(column, "=", value);
    public TableQuery Where(string column, string op, object? value) => AddWhere("AND", column, op, value);
    public TableQuery OrWhere(string column, object? value) => OrWhere(column, "=", value);
    public TableQuery OrWhere(string column, string op, object? value) => AddWhere("OR", column, op, value);

    /// <summary>A parenthesized group: <c>.Where(q => q.Where("a", 1).OrWhere("b", 2))</c>.</summary>
    public TableQuery Where(Action<TableQuery> group) => AddGroup("AND", group);
    public TableQuery OrWhere(Action<TableQuery> group) => AddGroup("OR", group);

    public TableQuery WhereIn(string column, IEnumerable values) => AddIn("AND", column, values, not: false);
    public TableQuery WhereNotIn(string column, IEnumerable values) => AddIn("AND", column, values, not: true);
    public TableQuery OrWhereIn(string column, IEnumerable values) => AddIn("OR", column, values, not: false);
    public TableQuery OrWhereNotIn(string column, IEnumerable values) => AddIn("OR", column, values, not: true);

    public TableQuery WhereNull(string column) => Raw("AND", $"{Q(column)} IS NULL");
    public TableQuery WhereNotNull(string column) => Raw("AND", $"{Q(column)} IS NOT NULL");
    public TableQuery OrWhereNull(string column) => Raw("OR", $"{Q(column)} IS NULL");
    public TableQuery OrWhereNotNull(string column) => Raw("OR", $"{Q(column)} IS NOT NULL");

    public TableQuery WhereBetween(string column, object? from, object? to) => Raw("AND", $"{Q(column)} BETWEEN {Marker} AND {Marker}", from, to);
    public TableQuery WhereNotBetween(string column, object? from, object? to) => Raw("AND", $"{Q(column)} NOT BETWEEN {Marker} AND {Marker}", from, to);

    /// <summary>Compare two columns: <c>.WhereColumn("updated_at", ">", "created_at")</c>.</summary>
    public TableQuery WhereColumn(string first, string op, string second) => Raw("AND", $"{Q(first)} {CheckOperator(op)} {Q(second)}");

    /// <summary>Raw SQL with <c>?</c> placeholders: <c>.WhereRaw("price > ? * 2", 10)</c>.</summary>
    public TableQuery WhereRaw(string sql, params object?[] bindings) => Raw("AND", sql.Replace('?', Marker), bindings);
    public TableQuery OrWhereRaw(string sql, params object?[] bindings) => Raw("OR", sql.Replace('?', Marker), bindings);

    /// <summary>
    /// Equality on a text column (<see cref="Blueprint.Text"/>). Oracle stores those as NCLOB, which <c>=</c> cannot compare.
    /// </summary>
    internal TableQuery WhereText(string column, string value) => connection.Dialect == "oracle"
        ? Raw("AND", $"DBMS_LOB.COMPARE({Q(column)}, TO_NCLOB({Marker})) = 0", value)
        : Where(column, value);

    TableQuery AddWhere(string boolean, string column, string op, object? value)
    {
        op = op.ToLowerInvariant();
        if (value is null && op is "=") return Raw(boolean, $"{Q(column)} IS NULL");
        if (value is null && op is "!=" or "<>") return Raw(boolean, $"{Q(column)} IS NOT NULL");
        // Oracle stores an empty string as NULL.
        if (value is "" && connection.Dialect == "oracle" && op is "=") return Raw(boolean, $"{Q(column)} IS NULL");
        if (value is "" && connection.Dialect == "oracle" && op is "!=" or "<>") return Raw(boolean, $"{Q(column)} IS NOT NULL");
        return Raw(boolean, $"{Q(column)} {CheckOperator(op).ToUpperInvariant()} {Marker}", value);
    }

    TableQuery AddIn(string boolean, string column, IEnumerable values, bool not)
    {
        var list = values.Cast<object?>().ToList();
        if (list.Count == 0) return Raw(boolean, not ? "1 = 1" : "1 = 0");   // like Laravel: IN () matches nothing
        return Raw(boolean, $"{Q(column)} {(not ? "NOT IN" : "IN")} ({string.Join(", ", list.Select(_ => Marker))})", [.. list]);
    }

    TableQuery AddGroup(string boolean, Action<TableQuery> build)
    {
        var nested = new TableQuery(connection, table);
        build(nested);
        if (nested.wheres.Count == 0) return this;
        var (sql, values) = Conditions(nested.wheres);
        wheres.Add((boolean, "(" + sql + ")", values));
        return this;
    }

    TableQuery Raw(string boolean, string sql, params object?[] values)
    {
        wheres.Add((boolean, sql, [.. values]));
        return this;
    }

    static string CheckOperator(string op) =>
        Operators.Contains(op.ToLowerInvariant()) ? op : throw new ArgumentException($"Operator '{op}' is not allowed.", nameof(op));

    // ---- grouping and ordering ----

    public TableQuery GroupBy(params object[] by) { groups.AddRange(by.Select(Column)); return this; }

    public TableQuery Having(object column, string op, object? value)
    {
        havings.Add(("AND", $"{Column(column)} {CheckOperator(op).ToUpperInvariant()} {Marker}", [value]));
        return this;
    }

    public TableQuery HavingRaw(string sql, params object?[] bindings)
    {
        havings.Add(("AND", sql.Replace('?', Marker), [.. bindings]));
        return this;
    }

    public TableQuery OrderBy(object column, bool descending = false)
    {
        orders.Add($"{Column(column)} {(descending ? "DESC" : "ASC")}");
        return this;
    }

    public TableQuery OrderByDesc(object column) => OrderBy(column, descending: true);
    public TableQuery Latest(string column = "created_at") => OrderBy(column, descending: true);
    public TableQuery Oldest(string column = "created_at") => OrderBy(column);

    public TableQuery InRandomOrder()
    {
        orders.Add(connection.Dialect switch { "mysql" => "RAND()", "sqlsrv" => "NEWID()", "oracle" => "DBMS_RANDOM.VALUE", _ => "RANDOM()" });
        return this;
    }

    // ---- vector similarity (PostgreSQL with pgvector; cosine distance, the <=> operator) ----
    // Each method also takes a loader (Func<Task<float[]>>), run once when the query executes: DotBlaze.AI uses it to
    // embed a search string, so .WhereVectorSimilarTo("embedding", "query text") still chains.

    /// <summary>
    /// Rows whose cosine similarity to <paramref name="vector"/> is at least <paramref name="minSimilarity"/> (1 = identical),
    /// ordered most similar first unless <paramref name="order"/> is false.
    /// </summary>
    public TableQuery WhereVectorSimilarTo(string column, float[] vector, double minSimilarity = 0.6, bool order = true) =>
        VectorWhere("AND", column, VectorBinding(vector), minSimilarity, order);
    public TableQuery WhereVectorSimilarTo(string column, Func<Task<float[]>> vector, double minSimilarity = 0.6, bool order = true) =>
        VectorWhere("AND", column, VectorBinding(vector), minSimilarity, order);
    public TableQuery OrWhereVectorSimilarTo(string column, float[] vector, double minSimilarity = 0.6, bool order = true) =>
        VectorWhere("OR", column, VectorBinding(vector), minSimilarity, order);
    public TableQuery OrWhereVectorSimilarTo(string column, Func<Task<float[]>> vector, double minSimilarity = 0.6, bool order = true) =>
        VectorWhere("OR", column, VectorBinding(vector), minSimilarity, order);

    /// <summary>Rows whose cosine distance to <paramref name="vector"/> is at most <paramref name="maxDistance"/> (0 = identical, 2 = opposite).</summary>
    public TableQuery WhereVectorDistanceLessThan(string column, float[] vector, double maxDistance) =>
        Raw("AND", $"{VectorDistance(column)} <= {Marker}", VectorBinding(vector), maxDistance);
    public TableQuery WhereVectorDistanceLessThan(string column, Func<Task<float[]>> vector, double maxDistance) =>
        Raw("AND", $"{VectorDistance(column)} <= {Marker}", VectorBinding(vector), maxDistance);
    public TableQuery OrWhereVectorDistanceLessThan(string column, float[] vector, double maxDistance) =>
        Raw("OR", $"{VectorDistance(column)} <= {Marker}", VectorBinding(vector), maxDistance);
    public TableQuery OrWhereVectorDistanceLessThan(string column, Func<Task<float[]>> vector, double maxDistance) =>
        Raw("OR", $"{VectorDistance(column)} <= {Marker}", VectorBinding(vector), maxDistance);

    /// <summary>Add the cosine distance as a column (<c>table.*</c> stays selected when nothing else is).</summary>
    public TableQuery SelectVectorDistance(string column, float[] vector, string @as = "distance") => VectorSelect(column, VectorBinding(vector), @as);
    public TableQuery SelectVectorDistance(string column, Func<Task<float[]>> vector, string @as = "distance") => VectorSelect(column, VectorBinding(vector), @as);

    /// <summary>Order by cosine distance, nearest first.</summary>
    public TableQuery OrderByVectorDistance(string column, float[] vector) => VectorOrder(column, VectorBinding(vector));
    public TableQuery OrderByVectorDistance(string column, Func<Task<float[]>> vector) => VectorOrder(column, VectorBinding(vector));

    TableQuery VectorWhere(string boolean, string column, object binding, double minSimilarity, bool order)
    {
        Raw(boolean, $"1 - {VectorDistance(column)} >= {Marker}", binding, minSimilarity);
        return order ? VectorOrder(column, binding) : this;
    }

    TableQuery VectorSelect(string column, object binding, string @as)
    {
        if (columns.Count == 0) columns.Add(Q(table + ".*"));
        columns.Add($"{VectorDistance(column)} AS {Q(@as)}");
        columnBindings.Add(binding);
        return this;
    }

    TableQuery VectorOrder(string column, object binding)
    {
        orders.Add($"{VectorDistance(column)} ASC");
        orderBindings.Add(binding);
        return this;
    }

    string VectorDistance(string column) => $"({Q(column)} <=> {Marker}::vector)";

    // Sent as the text form "[0.1,0.2]" and cast with ::vector, never written into the SQL.
    object VectorBinding(object vector)
    {
        if (connection.Dialect != "pgsql")
            throw new NotSupportedException($"Vector similarity queries need PostgreSQL with the pgvector extension; the '{connection.Dialect}' connection does not support them. " +
                                            "Load the rows and rank them in memory with VectorMath.RankBySimilarity instead.");
        return vector is Func<Task<float[]>> load ? new DeferredVector(load) : VectorMath.ToLiteral((float[])vector);
    }

    public TableQuery Limit(int count) { limit = count; return this; }
    public TableQuery Take(int count) => Limit(count);
    public TableQuery Offset(int count) { offset = count; return this; }
    public TableQuery Skip(int count) => Offset(count);
    public TableQuery ForPage(int page, int perPage = 15) => Offset((Math.Max(1, page) - 1) * perPage).Limit(perPage);

    // ---- locking ----

    /// <summary>
    /// Lock the returned rows until the current <see cref="DB.Transaction"/> ends (<c>SELECT ... FOR UPDATE</c>): other
    /// transactions wait before they lock or change them. Aggregates such as Count() do not lock.
    /// SQLite locks the whole database instead of rows.
    /// </summary>
    public TableQuery LockForUpdate() { rowLock = RowLock.Update; return this; }

    /// <summary>
    /// Keep the returned rows from being changed until the current <see cref="DB.Transaction"/> ends; several transactions
    /// can hold a shared lock on the same rows. Not available on Oracle.
    /// </summary>
    public TableQuery SharedLock() { rowLock = RowLock.Share; return this; }

    // ---- reading ----

    public async Task<List<Dictionary<string, object?>>> Get()
    {
        if (rowLock != RowLock.None) RowLocks.RequireTransaction(connection.Context);
        var (sql, bindings) = SelectSql();
        var rows = new List<Dictionary<string, object?>>();
        await connection.Read(sql, bindings, reader =>
        {
            var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < reader.FieldCount; i++) row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            rows.Add(row);
            return true;
        });
        return rows;
    }

    /// <summary>Rows mapped to <typeparamref name="T"/> by column name (snake_case or PascalCase).</summary>
    public async Task<List<T>> Get<T>() where T : new()
    {
        if (rowLock != RowLock.None) RowLocks.RequireTransaction(connection.Context);
        var (sql, bindings) = SelectSql();
        return await connection.Select<T>(sql, bindings);
    }

    public async Task<Dictionary<string, object?>?> First() => (await Clone().Limit(1).Get()).FirstOrDefault();
    public async Task<T?> First<T>() where T : class, new() => (await Clone().Limit(1).Get<T>()).FirstOrDefault();

    public Task<Dictionary<string, object?>?> Find(object id, string column = "id") => Clone().Where(column, id).First();

    /// <summary>One column of the first row.</summary>
    public async Task<object?> Value(string column) => (await Clone().Select(column).Limit(1).Get()).FirstOrDefault()?.Values.First();

    /// <summary>One column of every row.</summary>
    public async Task<List<object?>> Pluck(string column) =>
        [.. (await Clone().Select(column).Get()).Select(r => r.Values.First())];

    /// <summary>One column of every row, keyed by another: <c>Pluck("title", "id")</c>.</summary>
    public async Task<Dictionary<object, object?>> Pluck(string value, string key) =>
        (await Clone().Select(value, key).Get()).ToDictionary(r => r.Values.ElementAt(1)!, r => r.Values.First());

    public async Task<long> Count(string column = "*") => Convert.ToInt64(await Aggregate("COUNT", column) ?? 0);
    public Task<object?> Max(string column) => Aggregate("MAX", column);
    public Task<object?> Min(string column) => Aggregate("MIN", column);
    public async Task<decimal> Sum(string column) => Convert.ToDecimal(await Aggregate("SUM", column) ?? 0m);
    public async Task<decimal?> Avg(string column) => await Aggregate("AVG", column) is { } v ? Convert.ToDecimal(v) : null;
    public async Task<bool> Exists() => await Clone().Limit(1).Get() is { Count: > 0 };
    public async Task<bool> DoesntExist() => !await Exists();

    async Task<object?> Aggregate(string function, string column)
    {
        var target = column == "*" ? "*" : Q(column);
        // With grouping or DISTINCT the aggregate counts the result rows, like Laravel.
        if (groups.Count > 0 || distinct)
        {
            var (inner, innerBindings) = Clone().ClearOrderAndPage().SelectSql();
            return await connection.Scalar($"SELECT {function}({(column == "*" ? "*" : "t." + Q(column.Split('.').Last()))}) FROM ({inner}) t", innerBindings);
        }
        var copy = Clone().ClearOrderAndPage();
        copy.ClearColumns();
        copy.columns.Add($"{function}({target})");
        var (sql, bindings) = copy.SelectSql();
        return await connection.Scalar(sql, bindings);
    }

    /// <summary>
    /// Process the rows in chunks of <paramref name="count"/>; return false from the callback to stop.
    /// Needs an order (as in Laravel), so pages are stable. When the callback updates the rows, use <see cref="ChunkById"/>.
    /// </summary>
    public async Task<bool> Chunk(int count, Func<List<Dictionary<string, object?>>, Task<bool>> callback)
    {
        if (orders.Count == 0) throw new InvalidOperationException("Chunk needs an order: call OrderBy first.");
        for (var page = 1; ; page++)
        {
            var rows = await Clone().ForPage(page, count).Get();
            if (rows.Count == 0) return true;
            if (!await callback(rows)) return false;
            if (rows.Count < count) return true;
        }
    }

    /// <summary>Chunks by the key column (<c>id &gt; last id</c>), safe when the callback updates or deletes the rows.</summary>
    public async Task<bool> ChunkById(int count, Func<List<Dictionary<string, object?>>, Task<bool>> callback, string column = "id")
    {
        object? last = null;
        while (true)
        {
            var query = Clone();
            query.orders.Clear();
            query.orderBindings.Clear();
            if (last is not null) query.Where(column, ">", last);
            var rows = await query.OrderBy(column).Limit(count).Get();
            if (rows.Count == 0) return true;
            if (!await callback(rows)) return false;
            if (rows.Count < count) return true;
            last = rows[^1][column.Split('.').Last()];
        }
    }

    public async Task<Paginator<Dictionary<string, object?>>> Paginate(int perPage = 15, int? page = null)
    {
        var current = Math.Max(1, page ?? Pages.CurrentFromRequest());
        var total = (int)await Count();
        var items = await Clone().ForPage(current, perPage).Get();
        return new Paginator<Dictionary<string, object?>>(new(items), total, perPage, current);
    }

    public async Task<SimplePaginator<Dictionary<string, object?>>> SimplePaginate(int perPage = 15, int? page = null)
    {
        var current = Math.Max(1, page ?? Pages.CurrentFromRequest());
        var items = await Clone().Offset((current - 1) * perPage).Limit(perPage + 1).Get();
        return new SimplePaginator<Dictionary<string, object?>>(new(items.Take(perPage)), perPage, current, items.Count > perPage);
    }

    // ---- writing ----

    /// <summary>Insert one row (an object or dictionary) or several (a list of them).</summary>
    public async Task<int> Insert(object values)
    {
        var rows = Rows(values);
        var (sql, bindings) = InsertSql(rows);
        var affected = await connection.Execute(sql, bindings);
        return connection.Dialect == "oracle" && rows.Count > 1 ? rows.Count : affected;
    }

    /// <summary>Insert one row and return its auto-increment key.</summary>
    public async Task<long> InsertGetId(object values, string sequence = "id")
    {
        var row = Naming.ToDictionary(values);
        var columnList = string.Join(", ", row.Keys.Select(Q));
        var placeholders = string.Join(", ", row.Keys.Select((_, i) => $"{{{i}}}"));
        if (connection.Dialect == "oracle")
            return await connection.InsertGetId($"INSERT INTO {Table(table)} ({columnList}) VALUES ({placeholders})", [.. row.Values], Q(sequence));
        var sql = connection.Dialect switch
        {
            "sqlsrv" => $"INSERT INTO {Table(table)} ({columnList}) OUTPUT INSERTED.{Q(sequence)} VALUES ({placeholders})",
            "mysql" => $"INSERT INTO {Table(table)} ({columnList}) VALUES ({placeholders}); SELECT LAST_INSERT_ID()",
            _ => $"INSERT INTO {Table(table)} ({columnList}) VALUES ({placeholders}) RETURNING {Q(sequence)}",
        };
        return Convert.ToInt64(await connection.Scalar(sql, [.. row.Values]));
    }

    /// <summary>
    /// Insert rows, or update the given columns of rows that already exist with the same <paramref name="uniqueBy"/>
    /// values (which need a unique index). By default every column except the unique ones is updated.
    /// </summary>
    public Task<int> Upsert(object values, string[] uniqueBy, string[]? update = null)
    {
        var (sql, bindings) = UpsertSql(values, uniqueBy, update);
        return connection.Execute(sql, bindings);
    }

    internal (string Sql, object?[] Bindings) UpsertSql(object values, string[] uniqueBy, string[]? update = null)
    {
        var rows = Rows(values);
        var cols = rows.SelectMany(r => r.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        update ??= [.. cols.Where(c => !uniqueBy.Contains(c, StringComparer.OrdinalIgnoreCase))];
        if (connection.Dialect == "oracle")
        {
            if (uniqueBy.Length == 0) throw new ArgumentException("Upsert needs at least one unique column.", nameof(uniqueBy));
            if (update.Any(c => uniqueBy.Contains(c, StringComparer.OrdinalIgnoreCase)))
                throw new ArgumentException("Oracle cannot update columns used in the MERGE condition.", nameof(update));
            var bindings = new List<object?>();
            var source = string.Join(" UNION ALL ", rows.Select(r => "SELECT " + string.Join(", ", cols.Select(c =>
            {
                bindings.Add(r.GetValueOrDefault(c));
                return $"{{{bindings.Count - 1}}} {Q(c)}";
            })) + " FROM DUAL"));
            var on = string.Join(" AND ", uniqueBy.Select(c => $"target.{Q(c)} = source.{Q(c)}"));
            var set = string.Join(", ", update.Select(c => $"target.{Q(c)} = source.{Q(c)}"));
            var sql = $"MERGE INTO {Table(table)} target USING ({source}) source ON ({on})"
                      + (update.Length > 0 ? $" WHEN MATCHED THEN UPDATE SET {set}" : "")
                      + $" WHEN NOT MATCHED THEN INSERT ({string.Join(", ", cols.Select(Q))}) VALUES ({string.Join(", ", cols.Select(c => "source." + Q(c)))})";
            return (sql, [.. bindings]);
        }
        if (connection.Dialect == "sqlsrv")
        {
            var bindings = new List<object?>();
            var valueRows = string.Join(", ", rows.Select(r => "(" + string.Join(", ", cols.Select(c => { bindings.Add(r.GetValueOrDefault(c)); return $"{{{bindings.Count - 1}}}"; })) + ")"));
            var on = string.Join(" AND ", uniqueBy.Select(u => $"target.{Q(u)} = source.{Q(u)}"));
            var set = string.Join(", ", update.Select(c => $"{Q(c)} = source.{Q(c)}"));
            var sql = $"MERGE INTO {Table(table)} AS target USING (VALUES {valueRows}) AS source ({string.Join(", ", cols.Select(Q))}) ON {on}"
                      + (update.Length > 0 ? $" WHEN MATCHED THEN UPDATE SET {set}" : "")
                      + $" WHEN NOT MATCHED THEN INSERT ({string.Join(", ", cols.Select(Q))}) VALUES ({string.Join(", ", cols.Select(c => "source." + Q(c)))});";
            return (sql, [.. bindings]);
        }

        var (insert, insertBindings) = InsertSql(rows);
        var conflict = connection.Dialect == "mysql"
            ? update.Length > 0 ? " ON DUPLICATE KEY UPDATE " + string.Join(", ", update.Select(c => $"{Q(c)} = VALUES({Q(c)})")) : ""
            : $" ON CONFLICT ({string.Join(", ", uniqueBy.Select(Q))}) " +
              (update.Length > 0 ? "DO UPDATE SET " + string.Join(", ", update.Select(c => $"{Q(c)} = excluded.{Q(c)}")) : "DO NOTHING");
        if (connection.Dialect == "mysql" && update.Length == 0) insert = "INSERT IGNORE" + insert["INSERT".Length..];
        return (insert + conflict, insertBindings);
    }

    public Task<int> Update(object values)
    {
        var data = Naming.ToDictionary(values);
        var set = string.Join(", ", data.Keys.Select((k, i) => $"{Q(k)} = {{{i}}}"));
        var (where, bindings) = WhereSql(data.Count);
        return connection.Execute($"UPDATE {Table(table)} SET {set}{where}", [.. data.Values, .. bindings]);
    }

    /// <summary>Add to a numeric column (and optionally set other columns): <c>.Increment("votes", 5)</c>.</summary>
    public Task<int> Increment(string column, decimal amount = 1, object? extra = null)
    {
        var data = extra is null ? new Dictionary<string, object?>() : Naming.ToDictionary(extra);
        var set = string.Join("", data.Keys.Select((k, i) => $", {Q(k)} = {{{i + 1}}}"));
        var (where, bindings) = WhereSql(data.Count + 1);
        return connection.Execute($"UPDATE {Table(table)} SET {Q(column)} = {Q(column)} + {{0}}{set}{where}", [amount, .. data.Values, .. bindings]);
    }

    public Task<int> Decrement(string column, decimal amount = 1, object? extra = null) => Increment(column, -amount, extra);

    public Task<int> Delete()
    {
        var (where, bindings) = WhereSql(0);
        return connection.Execute($"DELETE FROM {Table(table)}{where}", bindings);
    }

    /// <summary>Delete every row (and reset the auto-increment where the database supports it).</summary>
    public Task<int> Truncate() =>
        connection.Execute(connection.Dialect == "sqlite" ? $"DELETE FROM {Table(table)}" : $"TRUNCATE TABLE {Table(table)}", []);

    // ---- SQL ----

    /// <summary>The SQL and bindings this query would run (bindings as {0}, {1}, ...).</summary>
    public (string Sql, object?[] Bindings) ToSql() => SelectSql();

    TableQuery Clone()
    {
        var copy = new TableQuery(connection, table) { distinct = distinct, limit = limit, offset = offset, rowLock = rowLock };
        copy.columns.AddRange(columns);
        copy.columnBindings.AddRange(columnBindings);
        copy.joins.AddRange(joins);
        copy.wheres.AddRange(wheres);
        copy.groups.AddRange(groups);
        copy.havings.AddRange(havings);
        copy.orders.AddRange(orders);
        copy.orderBindings.AddRange(orderBindings);
        return copy;
    }

    void ClearColumns()
    {
        columns.Clear();
        columnBindings.Clear();
    }

    TableQuery ClearOrderAndPage()
    {
        orders.Clear();
        orderBindings.Clear();
        limit = offset = null;
        rowLock = RowLock.None;   // databases refuse row locks on aggregates
        return this;
    }

    (string Sql, object?[] Bindings) SelectSql()
    {
        var bindings = new List<object?>();
        var sb = new StringBuilder("SELECT ");
        if (distinct) sb.Append("DISTINCT ");
        sb.Append(columns.Count > 0 ? Number(string.Join(", ", columns), bindings, columnBindings) : "*").Append(" FROM ").Append(Table(table))
            .Append(RowLocks.TableHint(connection.Dialect, rowLock));
        // Oracle refuses FOR UPDATE together with FETCH: select the page's ROWIDs in a subquery and lock those rows.
        var lockPage = connection.Dialect == "oracle" && rowLock != RowLock.None && (limit is not null || offset is not null);
        if (lockPage)
        {
            if (joins.Count > 0 || groups.Count > 0 || distinct)
                throw new NotSupportedException("Oracle cannot lock rows in a limited query with joins, grouping, or DISTINCT.");
            RowLocks.Suffix(connection.Dialect, rowLock);   // rejects shared locks
            sb.Append(" WHERE ROWID IN (SELECT ROWID FROM ").Append(Table(table));
        }
        foreach (var join in joins) sb.Append(' ').Append(join);

        if (wheres.Count > 0)
        {
            var (sql, values) = Conditions(wheres);
            sb.Append(" WHERE ").Append(Number(sql, bindings, values));
        }
        if (groups.Count > 0) sb.Append(" GROUP BY ").Append(string.Join(", ", groups));
        if (havings.Count > 0)
        {
            var (sql, values) = Conditions(havings);
            sb.Append(" HAVING ").Append(Number(sql, bindings, values));
        }

        var page = limit is not null || offset is not null;
        if (orders.Count > 0) sb.Append(" ORDER BY ").Append(Number(string.Join(", ", orders), bindings, orderBindings));
        else if (page && connection.Dialect == "sqlsrv") sb.Append(" ORDER BY (SELECT NULL)");

        if (page)
        {
            if (connection.Dialect is "sqlsrv" or "oracle")
            {
                sb.Append($" OFFSET {offset ?? 0} ROWS");
                if (limit is not null) sb.Append($" FETCH NEXT {limit} ROWS ONLY");
            }
            else
            {
                var noLimit = connection.Dialect switch { "mysql" => "18446744073709551615", "sqlite" => "-1", _ => "ALL" };
                sb.Append($" LIMIT {(limit?.ToString() ?? noLimit)}");
                if (offset is > 0) sb.Append($" OFFSET {offset}");
            }
        }
        if (lockPage)
        {
            sb.Append(')');
            if (orders.Count > 0) sb.Append(" ORDER BY ").Append(Number(string.Join(", ", orders), bindings, orderBindings));
        }
        // PostgreSQL: with joins, lock only this table's rows (the name after "as", or the table without its schema).
        var name = joins.Count > 0 ? Q(table.Split(' ', StringSplitOptions.RemoveEmptyEntries)[^1].Split('.')[^1]) : null;
        sb.Append(RowLocks.Suffix(connection.Dialect, rowLock, name));
        return (sb.ToString(), [.. bindings]);
    }

    (string Where, object?[] Bindings) WhereSql(int offset)
    {
        if (wheres.Count == 0) return ("", []);
        var bindings = new List<object?>();
        var (sql, values) = Conditions(wheres);
        var numbered = Number(sql, bindings, values, offset);
        return (" WHERE " + numbered, [.. bindings]);
    }

    static (string Sql, List<object?> Values) Conditions(List<(string Boolean, string Sql, List<object?> Values)> list)
    {
        var sb = new StringBuilder();
        var values = new List<object?>();
        for (var i = 0; i < list.Count; i++)
        {
            if (i > 0) sb.Append(' ').Append(list[i].Boolean).Append(' ');
            sb.Append(list[i].Sql);
            values.AddRange(list[i].Values);
        }
        return (sb.ToString(), values);
    }

    // Replaces each marker with {n} and collects the values in order.
    static string Number(string sql, List<object?> bindings, List<object?> values, int offset = 0)
    {
        var sb = new StringBuilder();
        var next = 0;
        foreach (var c in sql)
        {
            if (c != Marker) { sb.Append(c); continue; }
            sb.Append('{').Append(offset + bindings.Count).Append('}');
            bindings.Add(Plain(values[next++]));
        }
        return sb.ToString();
    }

    static object? Plain(object? value) => value is JsonElement json ? json.ToString() : value;

    internal (string Sql, object?[] Bindings) InsertSql(List<Dictionary<string, object?>> rows)
    {
        var cols = rows.SelectMany(r => r.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var bindings = new List<object?>();
        var valueRows = rows.Select(r => "(" + string.Join(", ", cols.Select(c =>
        {
            bindings.Add(r.TryGetValue(c, out var v) ? v : null);
            return $"{{{bindings.Count - 1}}}";
        })) + ")");
        var target = $"{Table(table)} ({string.Join(", ", cols.Select(Q))})";
        if (connection.Dialect == "oracle" && rows.Count > 1)
        {
            // Separate INSERTs let Oracle generate a distinct identity for every row.
            var sql = "BEGIN " + string.Join(" ", valueRows.Select(row => $"INSERT INTO {target} VALUES {row};")) + " END;";
            return (sql, [.. bindings]);
        }
        return ($"INSERT INTO {target} VALUES {string.Join(", ", valueRows)}", [.. bindings]);
    }

    static List<Dictionary<string, object?>> Rows(object values)
    {
        var rows = values is IEnumerable list and not string and not IDictionary
            ? list.Cast<object>().Select(Naming.ToDictionary).ToList()
            : [Naming.ToDictionary(values)];
        if (rows.Count == 0) throw new ArgumentException("No rows to insert.", nameof(values));
        return rows;
    }
}

/// <summary>A vector binding loaded once, when the query first runs (see <see cref="DatabaseConnection"/>).</summary>
internal sealed class DeferredVector(Func<Task<float[]>> load)
{
    readonly Lazy<Task<string>> literal = new(async () => VectorMath.ToLiteral(await load()));

    public Task<string> Literal() => literal.Value;

    public override string ToString() => "(vector loaded when the query runs)";

    public static async Task<object?[]> Resolve(object?[] bindings)
    {
        if (!bindings.Any(b => b is DeferredVector)) return bindings;
        var resolved = new object?[bindings.Length];
        for (var i = 0; i < bindings.Length; i++) resolved[i] = bindings[i] is DeferredVector v ? await v.Literal() : bindings[i];
        return resolved;
    }
}
