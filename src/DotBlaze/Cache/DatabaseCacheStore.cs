using System.Data.Common;
using System.Text;

namespace DotBlaze;

/// <summary>
/// Cache store in database tables (driver "database"): shared by every server without Redis. Values are stored as text
/// (the cache stores JSON); expirations as Unix milliseconds. Counters and locks are atomic through conditional updates.
/// </summary>
internal sealed class DatabaseCacheStore(string? connection, string table, string lockTable, string prefix) : ICacheStore
{
    const long Forever = 9_999_999_999_999;
    static long Now => Date.UtcNow.ToUnixTimeMilliseconds();
    static long Expiry(TimeSpan? ttl) => ttl is { } t ? Now + (long)Math.Ceiling(t.TotalMilliseconds) : Forever;

    TableQuery Table(string name) => DB.Connection(connection).OnWriteConnection().Table(name);
    string Key(string key) => prefix + key;

    public async Task<byte[]?> Get(string key)
    {
        var row = await Table(table).Where("key", Key(key)).First();
        if (row is null) return null;
        if (Convert.ToInt64(row["expiration"]) <= Now)
        {
            await Table(table).Where("key", Key(key)).Where("expiration", "<=", Now).Delete();
            return null;
        }
        return Encoding.UTF8.GetBytes(row["value"]?.ToString() ?? "");
    }

    public Task Put(string key, byte[] value, TimeSpan? ttl) =>
        Table(table).Upsert(new { key = Key(key), value = Encoding.UTF8.GetString(value), expiration = Expiry(ttl) }, ["key"]);

    public Task<bool> Add(string key, byte[] value, TimeSpan? ttl) => Add(table, Key(key), Encoding.UTF8.GetString(value), ttl, "value");

    // Atomic: take over an expired row with a conditional update, or insert (a duplicate key means someone has it).
    async Task<bool> Add(string tableName, string key, string value, TimeSpan? ttl, string column)
    {
        var now = Now;
        var taken = await Table(tableName).Where("key", key).Where("expiration", "<=", now)
            .Update(new Dictionary<string, object?> { [column] = value, ["expiration"] = Expiry(ttl) });
        if (taken == 1) return true;
        try
        {
            await Table(tableName).Insert(new Dictionary<string, object?> { ["key"] = key, [column] = value, ["expiration"] = Expiry(ttl) });
            return true;
        }
        catch (DbException) { return false; }
        catch (InvalidOperationException e) when (e.InnerException is DbException) { return false; }
    }

    public async Task<long> Increment(string key, long by)
    {
        var full = Key(key);
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var row = await Table(table).Where("key", full).First();
            if (row is null || Convert.ToInt64(row["expiration"]) <= Now)
            {
                if (await Add(table, full, by.ToString(System.Globalization.CultureInfo.InvariantCulture), null, "value")) return by;
                continue;
            }
            var current = row["value"]?.ToString() ?? "0";
            var next = long.Parse(current, System.Globalization.CultureInfo.InvariantCulture) + by;
            // Optimistic: only if nobody changed it meanwhile.
            var updated = await Table(table).Where("key", full).WhereText("value", current)
                .Update(new { value = next.ToString(System.Globalization.CultureInfo.InvariantCulture) });
            if (updated == 1) return next;
        }
        throw new InvalidOperationException($"Could not increment cache key '{key}': too much contention.");
    }

    public async Task<bool> Forget(string key) => await Table(table).Where("key", Key(key)).Delete() > 0;

    // Some providers count only rows that changed, so an unchanged expiry needs the second look.
    public async Task<bool> Touch(string key, TimeSpan? ttl) =>
        await Table(table).Where("key", Key(key)).Where("expiration", ">", Now).Update(new { expiration = Expiry(ttl) }) > 0
        || await Table(table).Where("key", Key(key)).Where("expiration", ">", Now).First() is not null;

    public Task Flush() => prefix.Length == 0
        ? Table(table).Delete()
        : Table(table).Where("key", "like", prefix.Replace("%", "\\%").Replace("_", "\\_") + "%").Delete();

    public Task<bool> AcquireLock(string name, string owner, TimeSpan ttl) => Add(lockTable, Key(name), owner, ttl, "owner");

    public async Task<bool> ReleaseLock(string name, string owner) =>
        await Table(lockTable).Where("key", Key(name)).Where("owner", owner).Delete() == 1;
}
