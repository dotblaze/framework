using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Telescope;

public sealed class TelescopeController(IConfiguration config) : Controller
{
    TelescopeRecorder Recorder => HttpContext.RequestServices.GetRequiredService<TelescopeRecorder>();

    static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    // Large fields left out of lists (shown on the entry's page).
    static readonly string[] Heavy = ["html", "text", "response", "headers", "response_headers", "payload", "trace", "data", "bindings"];

    static ContentResult Data(object value) => new() { Content = JsonSerializer.Serialize(value, JsonOptions), ContentType = "application/json", StatusCode = 200 };

    async Task<IActionResult?> Denied() =>
        await Dashboard.Authorized(HttpContext, "viewTelescope", Telescope.AuthCallback) ? null : new StatusCodeResult(403);

    public async Task<IActionResult> Index()
    {
        if (await Denied() is { } denied) return denied;
        using var stream = typeof(Telescope).Assembly.GetManifestResourceStream("DotBlaze.Telescope.telescope.js")!;
        var script = await new StreamReader(stream).ReadToEndAsync();
        var path = "/" + (config["telescope:path"] ?? "telescope").Trim('/');
        return Content(Dashboard.Page(HttpContext, (config["app:name"] ?? "DotBlaze") + " – Telescope", path,
            """<div class="db-shell"><aside class="db-side"><div class="db-brand">Telescope</div><nav class="db-nav" id="nav"></nav></aside><main class="db-main" id="main"></main></div>""",
            script), "text/html; charset=utf-8");
    }

    public async Task<IActionResult> Status()
    {
        if (await Denied() is { } denied) return denied;
        return Data(new { enabled = Recorder.Enabled, recording = Recorder.Enabled && !Recorder.Paused });
    }

    static object Shape(Dictionary<string, object?> row, bool full)
    {
        var content = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>((string)row["content"]!)!;
        object body = full ? content : content.Where(kv => !Heavy.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
        return new
        {
            id = Convert.ToInt64(row["id"]),
            uuid = row["uuid"],
            batchId = row["batch_id"],
            familyHash = row["family_hash"],
            type = row["type"],
            content = body,
            tags = ((string?)row["tags"] ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries),
            createdAt = Convert.ToInt64(row["created_at"]),
        };
    }

    /// <summary>Newest first; <paramref name="before"/> pages back by id, <paramref name="tag"/> filters by tag, <paramref name="family"/> by family hash.</summary>
    public async Task<IActionResult> Entries(string? type = null, string? tag = null, long? before = null, string? family = null, string? batch = null)
    {
        if (await Denied() is { } denied) return denied;
        const int perPage = 50;
        var query = DB.Table("telescope_entries").OrderByDesc("id");
        if (type is { Length: > 0 }) query = query.Where("type", type);
        if (tag is { Length: > 0 }) query = query.Where("tags", "like", $"%|{tag.Trim()}|%");
        if (family is { Length: > 0 }) query = query.Where("family_hash", family);
        if (batch is { Length: > 0 }) query = query.Where("batch_id", batch);
        if (before is { } id) query = query.Where("id", "<", id);
        var rows = await query.Limit(perPage + 1).Get();

        // Exceptions show how often the same one happened.
        Dictionary<string, long> occurrences = [];
        var families = rows.Where(r => (string?)r["type"] == "exception" && r["family_hash"] is not null).Select(r => (string)r["family_hash"]!).Distinct().ToList();
        if (families.Count > 0)
            occurrences = (await DB.Table("telescope_entries").Select("family_hash", DB.Raw("COUNT(*) AS occurrences")).WhereIn("family_hash", families).GroupBy("family_hash").Get())
                .ToDictionary(r => (string)r["family_hash"]!, r => Convert.ToInt64(r["occurrences"]));

        return Data(new
        {
            entries = rows.Take(perPage).Select(r => Shape(r, full: false)),
            occurrences,
            more = rows.Count > perPage,
        });
    }

    public async Task<IActionResult> Show(string uuid)
    {
        if (await Denied() is { } denied) return denied;
        var row = await DB.Table("telescope_entries").Where("uuid", uuid).First();
        if (row is null) return NotFound();

        // The other entries of the same request/command/job, and for a job also the entries of its run.
        var batches = new List<string> { (string)row["batch_id"]! };
        var content = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>((string)row["content"]!)!;
        if (content.TryGetValue("processing_batch", out var run) && run.ValueKind == JsonValueKind.String) batches.Add(run.GetString()!);
        var related = (string)row["type"]! is "request" or "command" or "job" or "schedule"
            ? await DB.Table("telescope_entries").WhereIn("batch_id", batches).Where("uuid", "!=", uuid).OrderBy("id").Limit(500).Get()
            : [];
        var occurrences = (string)row["type"]! == "exception" && row["family_hash"] is { } hash
            ? await DB.Table("telescope_entries").Where("family_hash", hash).Count()
            : 0;
        return Data(new { entry = Shape(row, full: true), related = related.Select(r => Shape(r, full: false)), occurrences });
    }

    public async Task<IActionResult> Clear()
    {
        if (await Denied() is { } denied) return denied;
        var deleted = await DB.Table("telescope_entries").Delete();
        return Data(new { deleted });
    }

    public async Task<IActionResult> ToggleRecording()
    {
        if (await Denied() is { } denied) return denied;
        var paused = await Recorder.SetPaused(!Recorder.Paused);
        return Data(new { recording = !paused });
    }
}
