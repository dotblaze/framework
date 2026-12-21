using System.Text.RegularExpressions;

namespace DotBlaze.Scout;

/// <summary>Persistent search on the default connection. Register CreateTable and DropTable in one host migration.</summary>
public sealed class DatabaseIndex : IIndex
{
    const string Table = "scout_entries";
    readonly string name;

    public DatabaseIndex(string name)
    {
        if (!Regex.IsMatch(name, @"\A[a-z][a-z0-9_-]{0,62}\z"))
            throw new ArgumentException("Use a lowercase index name of up to 63 characters.", nameof(name));
        this.name = name;
    }

    public static void CreateTable()
    {
        Schema.Create(Table, t =>
        {
            t.Id();
            t.String("index_name", 63);
            t.BigInteger("tenant_id");
            t.BigInteger("record_id");
            t.Text("search_text").Nullable();
            t.Unique("index_name", "tenant_id", "record_id");
        });
        switch (DB.Connection().Dialect)
        {
            case "sqlite":
                Schema.Sql("CREATE VIRTUAL TABLE scout_fts USING fts5(search_text)");
                Schema.Sql("""
                    CREATE TRIGGER scout_insert AFTER INSERT ON scout_entries BEGIN
                        INSERT INTO scout_fts(rowid, search_text) VALUES (new.id, new.search_text);
                    END;
                    """);
                Schema.Sql("""
                    CREATE TRIGGER scout_update AFTER UPDATE OF search_text ON scout_entries BEGIN
                        UPDATE scout_fts SET search_text = new.search_text WHERE rowid = old.id;
                    END;
                    """);
                Schema.Sql("""
                    CREATE TRIGGER scout_delete AFTER DELETE ON scout_entries BEGIN
                        DELETE FROM scout_fts WHERE rowid = old.id;
                    END;
                    """);
                break;
            case "pgsql":
                Schema.Sql("CREATE INDEX scout_fts ON scout_entries USING gin (to_tsvector('simple', search_text))");
                break;
            case "mysql":
                Schema.Sql("CREATE FULLTEXT INDEX scout_fts ON scout_entries (search_text)");
                break;
        }
    }

    public static void DropTable()
    {
        Schema.DropIfExists(Table);
        if (DB.Connection().Dialect == "sqlite") Schema.DropIfExists("scout_fts");
    }

    TableQuery Rows(long tenant) => DB.Table(Table).Where("index_name", name).Where("tenant_id", tenant);

    public Task Save(Entry entry) => SaveBatch([entry], default);

    public async Task SaveBatch(IReadOnlyList<Entry> batch, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (batch.Count == 0) return;
        // A single MERGE or ON CONFLICT command must address each target row at most once.
        var entries = batch.GroupBy(e => (e.Tenant, e.Id)).Select(group => group.Last());
        await DB.Transaction(async () =>
        {
            foreach (var chunk in entries.Chunk(DB.Connection().Dialect == "oracle" ? 1 : 200))
            {
                token.ThrowIfCancellationRequested();
                await DB.Table(Table).Upsert(chunk.Select(e => new
                {
                    index_name = name, tenant_id = e.Tenant, record_id = e.Id, search_text = e.Text
                }).ToArray(), ["index_name", "tenant_id", "record_id"], ["search_text"]);
            }
            token.ThrowIfCancellationRequested();
        });
    }

    public Task Remove(long tenant, long id) => Rows(tenant).Where("record_id", id).Delete();

    public async Task<long[]> Match(long tenant, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        return await Ids(Matching(tenant, text));
    }

    public async Task<SearchPage<long>> MatchPage(long tenant, string text, PageRequest page, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(text)) return new([], page.Number, page.Size, 0);
        var query = Matching(tenant, text);
        var total = await query.Count();
        token.ThrowIfCancellationRequested();
        var ids = page.Offset >= total ? Array.Empty<long>() : await Ids(query.Offset(page.Offset).Limit(page.Size));
        return new(ids, page.Number, page.Size, total);
    }

    static async Task<long[]> Ids(TableQuery query) =>
        (await query.OrderBy("record_id").Pluck("record_id")).Select(value => Convert.ToInt64(value)).ToArray();

    TableQuery Matching(long tenant, string text)
    {
        var query = Rows(tenant);
        switch (DB.Connection().Dialect)
        {
            case "sqlite":
                // Quote every term so user input never becomes an FTS5 operator or column selector.
                var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                var terms = string.Join(" AND ", words.Select(w => "\"" + w.Replace("\"", "\"\"") + "\""));
                query.WhereRaw("id IN (SELECT rowid FROM scout_fts WHERE scout_fts MATCH ?)", terms);
                break;
            case "pgsql":
                query.WhereRaw("to_tsvector('simple', search_text) @@ plainto_tsquery('simple', ?)", text);
                break;
            case "mysql":
                query.WhereRaw("MATCH(search_text) AGAINST (? IN NATURAL LANGUAGE MODE)", text);
                break;
            case "sqlsrv":
                query.WhereRaw("CHARINDEX(LOWER(?), LOWER(search_text)) > 0", text);
                break;
            case "oracle":
                query.WhereRaw("INSTR(LOWER(\"search_text\"), LOWER(?)) > 0", text);
                break;
            default:
                throw new NotSupportedException("Unsupported Scout database.");
        }
        return query;
    }
}
