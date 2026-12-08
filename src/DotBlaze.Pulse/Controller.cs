using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Pulse;

public sealed class PulseController(IConfiguration config) : Controller
{
    static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    const int Buckets = 60;

    static ContentResult Payload(object value) => new() { Content = JsonSerializer.Serialize(value, JsonOptions), ContentType = "application/json", StatusCode = 200 };

    async Task<IActionResult?> Denied() =>
        await Dashboard.Authorized(HttpContext, "viewPulse", Pulse.AuthCallback) ? null : new StatusCodeResult(403);

    public async Task<IActionResult> Index()
    {
        if (await Denied() is { } denied) return denied;
        using var stream = typeof(Pulse).Assembly.GetManifestResourceStream("DotBlaze.Pulse.pulse.js")!;
        var script = await new StreamReader(stream).ReadToEndAsync();
        var path = "/" + (config["pulse:path"] ?? "pulse").Trim('/');
        return Content(Dashboard.Page(HttpContext, (config["app:name"] ?? "DotBlaze") + " – Pulse", path,
            """<div class="db-main" id="main" style="max-width:1500px;margin:0 auto"></div><nav id="nav" hidden></nav>""",
            script), "text/html; charset=utf-8");
    }

    sealed record Window(long Since, long Size, long Now, string Dialect)
    {
        public string Bucket => Dialect switch
        {
            "mysql" => $"({Quote(Dialect, "timestamp")} DIV {Size})",
            "oracle" => $"FLOOR({Quote(Dialect, "timestamp")} / {Size})",   // Oracle divides NUMBERs exactly
            _ => $"({Quote(Dialect, "timestamp")} / {Size})",
        };
        public string Value => Quote(Dialect, "value");
        /// <summary>A representative key per group. Oracle cannot aggregate an NCLOB, so it compares the first 2000 characters.</summary>
        public string MinKey => Dialect == "oracle" ? $"MIN(DBMS_LOB.SUBSTR({Quote(Dialect, "key")}, 2000, 1))" : $"MIN({Quote(Dialect, "key")})";
        public int Index(long bucket) => (int)(bucket - Since / Size);
    }

    static TableQuery Entries(string type, Window w) => DB.Table("pulse_entries").Where("type", type).Where("timestamp", ">=", w.Since);

    sealed record Top(string Key, long Count, long? Max, long Latest);

    static async Task<List<Top>> Tops(string type, Window w, bool byMax = false, int limit = 10) =>
        [.. (await Entries(type, w)
            .Select("key_hash", DB.Raw($"{w.MinKey} AS entry_key"), DB.Raw("COUNT(*) AS entry_count"), DB.Raw($"MAX({w.Value}) AS entry_max"), DB.Raw($"MAX({Quote(w.Dialect, "timestamp")}) AS entry_latest"))
            .GroupBy("key_hash").OrderByDesc(DB.Raw(byMax ? $"MAX({w.Value})" : "COUNT(*)")).Limit(limit).Get())
            .Select(r => new Top((string)r["entry_key"]!, Convert.ToInt64(r["entry_count"]), r["entry_max"] is null ? null : Convert.ToInt64(r["entry_max"]), Convert.ToInt64(r["entry_latest"])))];

    // "key" is a reserved word in MySQL.
    static string Quote(string dialect, string column) => dialect switch
    {
        "mysql" => $"`{column}`",
        "sqlsrv" => $"[{column}]",
        _ => $"\"{column}\"",
    };

    static string[] Parts(string key)
    {
        try { return JsonSerializer.Deserialize<string?[]>(key)!.Select(p => p ?? "").ToArray(); }
        catch (JsonException) { return [key]; }
    }

    /// <summary>Per key hash: counts (or averages) per bucket, for the small graphs.</summary>
    static async Task<Dictionary<(string Type, string Hash), long?[]>> Series(string[] types, Window w, bool average = false)
    {
        var rows = await DB.Table("pulse_entries")
            .Select("type", "key_hash", DB.Raw($"{w.Bucket} AS bucket"), DB.Raw(average ? $"AVG({w.Value}) AS amount" : "COUNT(*) AS amount"))
            .WhereIn("type", types).Where("timestamp", ">=", w.Since)
            .GroupBy("type", "key_hash", DB.Raw(w.Bucket)).Get();
        var series = new Dictionary<(string, string), long?[]>();
        foreach (var r in rows)
        {
            var key = ((string)r["type"]!, (string)r["key_hash"]!);
            // Counts are 0 where nothing happened; averages (server load) are null where there was no reading.
            if (!series.TryGetValue(key, out var values)) series[key] = values = average ? new long?[Buckets + 1] : Enumerable.Repeat<long?>(0, Buckets + 1).ToArray();
            var i = w.Index(Convert.ToInt64(r["bucket"]));
            if (i >= 0 && i < values.Length) values[i] = (long)Math.Round(Convert.ToDouble(r["amount"]));
        }
        return series;
    }

    public async Task<IActionResult> Data(string period = "1h")
    {
        if (await Denied() is { } denied) return denied;
        var seconds = period switch { "6h" => 6 * 3600, "24h" => 86400, "7d" => 7 * 86400, _ => 3600 };
        var now = Date.UtcNow.ToUnixTimeSeconds();
        var w = new Window(now - seconds, seconds / Buckets, now, DB.Connection().Dialect);
        var thresholds = new
        {
            requests = config.GetValue("pulse:recorders:slow_requests:threshold", 1000),
            queries = config.GetValue("pulse:recorders:slow_queries:threshold", 1000),
            jobs = config.GetValue("pulse:recorders:slow_jobs:threshold", 1000),
            outgoing = config.GetValue("pulse:recorders:slow_outgoing_requests:threshold", 1000),
        };

        return Payload(new
        {
            period, thresholds,
            servers = await Servers(w),
            usage = new { requests = await Usage("user_request", w), slowRequests = await Usage("slow_user_request", w), jobs = await Usage("user_job", w) },
            exceptions = (await Tops("exception", w)).Select(t => { var p = Parts(t.Key); return new { type = p[0], location = p.ElementAtOrDefault(1), count = t.Count, latest = t.Latest * 1000 }; }),
            slowRequests = (await Tops("slow_request", w)).Select(t => { var p = Parts(t.Key); return new { method = p[0], uri = p.ElementAtOrDefault(1), action = p.ElementAtOrDefault(2), count = t.Count, slowest = t.Max }; }),
            slowQueries = (await Tops("slow_query", w)).Select(t => new { sql = t.Key, count = t.Count, slowest = t.Max }),
            slowJobs = (await Tops("slow_job", w)).Select(t => new { job = t.Key, count = t.Count, slowest = t.Max }),
            slowOutgoing = (await Tops("slow_outgoing_request", w)).Select(t => { var p = Parts(t.Key); return new { method = p[0], uri = p.ElementAtOrDefault(1), count = t.Count, slowest = t.Max }; }),
            queues = await Queues(w),
            cache = await CacheStats(w),
        });
    }

    async Task<object> Servers(Window w)
    {
        var system = DB.Table("pulse_values").Where("type", "system");
        // Oracle cannot sort an NCLOB column.
        var rows = w.Dialect == "oracle"
            ? [.. (await system.Get()).OrderBy(r => (string?)r["key"], StringComparer.Ordinal)]
            : await system.OrderBy("key").Get();
        var series = await Series(["cpu", "memory"], w, average: true);
        return rows.Select(r =>
        {
            var hash = (string)r["key_hash"]!;
            var value = JsonSerializer.Deserialize<JsonElement>((string)r["value"]!);
            var updated = Convert.ToInt64(r["timestamp"]);
            return new
            {
                name = (string)r["key"]!,
                updatedAt = updated * 1000,
                online = w.Now - updated < 60,
                cpu = value.GetProperty("cpu").GetDouble(),
                memoryUsed = value.GetProperty("memory_used").GetInt64(),
                memoryTotal = value.GetProperty("memory_total").GetInt64(),
                storage = value.GetProperty("storage"),
                cpuSeries = series.GetValueOrDefault(("cpu", hash)) ?? new long?[Buckets + 1],
                memorySeries = series.GetValueOrDefault(("memory", hash)) ?? new long?[Buckets + 1],
            };
        }).ToList();
    }

    async Task<object> Usage(string type, Window w)
    {
        var tops = await Tops(type, w);
        var auth = HttpContext.RequestServices.GetRequiredService<AuthManager>();
        var result = new List<object>();
        foreach (var top in tops)
        {
            PulseUser user;
            try
            {
                var found = await auth.FindUserById(top.Key);
                user = found is null ? new PulseUser($"User {top.Key}", "deleted")
                    : Pulse.UserResolver?.Invoke(found)
                      ?? new PulseUser(found.GetType().GetProperty("Name")?.GetValue(found)?.ToString() ?? $"User {top.Key}", found.GetType().GetProperty("Email")?.GetValue(found)?.ToString());
            }
            catch (Exception) { user = new PulseUser($"User {top.Key}"); }
            result.Add(new { id = top.Key, name = user.Name, extra = user.Extra, avatar = user.Avatar, count = top.Count });
        }
        return result;
    }

    static readonly string[] QueueTypes = ["queued", "processing", "processed", "released", "failed"];

    static async Task<object> Queues(Window w)
    {
        var totals = await DB.Table("pulse_entries").Select("type", "key_hash", DB.Raw($"{w.MinKey} AS entry_key"), DB.Raw("COUNT(*) AS entry_count"))
            .WhereIn("type", QueueTypes).Where("timestamp", ">=", w.Since).GroupBy("type", "key_hash").Get();
        var series = await Series(QueueTypes, w);
        return totals.GroupBy(r => (string)r["key_hash"]!).Select(g => new
        {
            queue = (string)g.First()["entry_key"]!,
            counts = QueueTypes.ToDictionary(t => t, t => g.Where(r => (string)r["type"]! == t).Sum(r => Convert.ToInt64(r["entry_count"]))),
            series = QueueTypes.ToDictionary(t => t, t => series.GetValueOrDefault((t, g.Key)) ?? Enumerable.Repeat<long?>(0, Buckets + 1).ToArray()),
        }).OrderBy(q => q.queue, StringComparer.Ordinal).ToList();
    }

    static async Task<object> CacheStats(Window w)
    {
        var hits = await Entries("cache_hit", w).Count();
        var misses = await Entries("cache_miss", w).Count();
        var keys = await DB.Table("pulse_entries")
            .Select("key_hash", DB.Raw($"{w.MinKey} AS entry_key"),
                DB.Raw($"SUM(CASE WHEN {Quote(w.Dialect, "type")} = 'cache_hit' THEN 1 ELSE 0 END) AS hits"),
                DB.Raw($"SUM(CASE WHEN {Quote(w.Dialect, "type")} = 'cache_miss' THEN 1 ELSE 0 END) AS misses"))
            .WhereIn("type", new[] { "cache_hit", "cache_miss" }).Where("timestamp", ">=", w.Since)
            .GroupBy("key_hash").OrderByDesc(DB.Raw("COUNT(*)")).Limit(10).Get();
        return new
        {
            hits, misses,
            keys = keys.Select(k => new { key = (string)k["entry_key"]!, hits = Convert.ToInt64(k["hits"]), misses = Convert.ToInt64(k["misses"]) }),
        };
    }
}
