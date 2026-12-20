using System.Text.RegularExpressions;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.ActivityLog;

[Migration("2026_12_20_000002_create_activity_entries")]
public sealed class CreateActivityEntries : Migration
{
    public override void Up() => Schema.Create("activity_entries", t =>
    {
        t.Id();
        t.String("scope_key", 192);
        t.String("subject_type", 60);
        t.String("subject_key", 128);
        t.String("actor_key", 192);
        t.String("action_name", 96);
        t.String("correlation_id", 128);
        t.BigInteger("utc_ticks");
        t.Text("changes_json");
        t.Index(["scope_key", "subject_type", "subject_key", "utc_ticks", "id"], "activity_history");
        t.Index("utc_ticks", "id");
    });
    public override void Down() => Schema.DropIfExists("activity_entries");
}

public sealed record Change(string? Before, string? After);
public sealed class Entry
{
    public long Id { get; set; }
    public long UtcTicks { get; set; }
    public string ActorKey { get; set; } = "";
    public string ActionName { get; set; } = "";
    public string CorrelationId { get; set; } = "";
    public string ChangesJson { get; set; } = "";
    public DateTime Time => new(UtcTicks, DateTimeKind.Utc);
    public Dictionary<string, Change> Changes => JsonSerializer.Deserialize<Dictionary<string, Change>>(ChangesJson)!;
}

public sealed class Activity(string scope, string actor, string? correlationId = null)
{
    readonly string correlation = correlationId ?? System.Diagnostics.Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");

    static bool Safe(string name) => !new[] { "password", "secret", "token", "recoverycode", "credential", "apikey", "privatekey" }
        .Any(name.Replace("_", "").Replace("-", "").ToLowerInvariant().Contains);
    static string? Limit(string? s) => s?.Length > 1024 ? s[..1024] : s;
    internal static bool ValidScope(string value) => !string.IsNullOrEmpty(value) && Regex.IsMatch(value, @"\A[a-z0-9:_-]{1,192}\z");

    static void ValidateSubject(string scope, string type, string key)
    {
        if (!ValidScope(scope) || !Regex.IsMatch(type, @"\A[a-z0-9._:-]{1,60}\z")
            || !Regex.IsMatch(key, @"\A[a-z0-9._:-]{1,128}\z"))
            throw new ArgumentException("Supply normalized, unambiguous scope, type and record identifiers.");
    }

    static void RequireTransaction()
    {
        if (DB.Connection().Context.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Audited writes require an enclosing DB.Transaction on the default connection.");
    }

    /// <summary>Supply only explicitly selected, non-sensitive scalar changes.</summary>
    public Task Record(string type, string key, string action, IReadOnlyDictionary<string, Change> changes)
    {
        RequireTransaction();
        ValidateSubject(scope, type, key);
        if (string.IsNullOrWhiteSpace(actor) || string.IsNullOrWhiteSpace(action) || actor.Length > 192 || action.Length > 96 || correlation.Length > 128)
            throw new ArgumentException("Audit identity and action are required.");
        var safe = changes.Where(c => Safe(c.Key)).ToDictionary(c => c.Key,
            c => new Change(Limit(c.Value.Before), Limit(c.Value.After)));
        return DB.Table("activity_entries").Insert(new
        {
            scope_key = scope, actor_key = actor, subject_type = type, subject_key = key, action_name = action,
            correlation_id = correlation, utc_ticks = Date.UtcNow.UtcTicks, changes_json = JsonSerializer.Serialize(safe)
        });
    }

    public static Task<List<Entry>> History(string scope, string type, string key, int page = 1, int size = 20,
        string actorFilter = "", string actionFilter = "", bool lookAhead = false)
    {
        ValidateSubject(scope, type, key);
        if (page < 1 || size is < 1 or > 100) throw new ArgumentException();
        var rows = DB.Table("activity_entries").Where("scope_key", scope).Where("subject_type", type).Where("subject_key", key);
        if (actorFilter.Length > 0) rows.Where("actor_key", actorFilter);
        if (actionFilter.Length > 0) rows.Where("action_name", actionFilter);
        return rows.OrderByDesc("utc_ticks").OrderByDesc("id").Offset(checked((page - 1) * size)).Limit(size + (lookAhead ? 1 : 0)).Get<Entry>();
    }

    /// <summary>Register once in Provider.Boot. The resolver runs for each write, before persistence.</summary>
    public static void Observe<T>(string type, Func<T, string> key, Func<T, Activity> resolve, params string[] fields)
        where T : Model<T>, new()
    {
        if (typeof(T).IsDefined(typeof(ConnectionAttribute))) throw new ArgumentException("Only default connection models are supported.");
        var properties = fields.Distinct().Select(name => typeof(T).GetProperty(name) ?? throw new ArgumentException(name))
            .Where(p => Safe(p.Name) && !p.IsDefined(typeof(HiddenAttribute))).ToArray();
        if (properties.Length == 0 || properties.Any(p => p.PropertyType != typeof(string) && !p.PropertyType.IsValueType))
            throw new ArgumentException("Choose at least one visible scalar property.");
        var snapshots = new ConditionalWeakTable<T, Snapshot>();
        void Begin(T model, string action)
        {
            RequireTransaction();
            var original = model.GetOriginal();
            var before = properties.ToDictionary(p => p.Name, p => action == "created" ? null : Format(original.GetValueOrDefault(p.Name)));
            snapshots.AddOrUpdate(model, new(resolve(model), before, action));
        }
        async Task End(T model)
        {
            if (!snapshots.TryGetValue(model, out var state)) return;
            snapshots.Remove(model);
            var restoring = state.Action == "updated" && model is ISoftDeletes { DeletedAt: null } && model.WasChanged("DeletedAt");
            var changes = new Dictionary<string, Change>();
            foreach (var p in properties)
            {
                var old = state.Before[p.Name];
                var value = state.Action == "deleted" ? null : Format(p.GetValue(model));
                if (state.Action != "updated" || model.WasChanged(p.Name) && (restoring || old != value))
                    changes[p.Name] = new(old, value);
            }
            var action = state.Action == "deleted" && model is ISoftDeletes && model.Exists ? "trashed" : state.Action;
            if (restoring) await state.Log.Record(type, key(model), "restored", changes);
            else if (changes.Count != 0) await state.Log.Record(type, key(model), action, changes);
        }

        Event.Listen<Creating<T>>(e => Begin(e.Model, "created"));
        Event.Listen<Created<T>>(e => End(e.Model));
        Event.Listen<Updating<T>>(e => Begin(e.Model, "updated"));
        Event.Listen<Updated<T>>(e => End(e.Model));
        Event.Listen<Deleting<T>>(e => Begin(e.Model, "deleted"));
        Event.Listen<Deleted<T>>(e => End(e.Model));
        Event.Listen<Restoring<T>>(e => RequireTransaction());
        // Restore calls Save and emits Updated. Recording Restored as well would duplicate the entry.
    }

    static string? Format(object? value) => value is null ? null : Limit(Convert.ToString(value, CultureInfo.InvariantCulture));
    sealed record Snapshot(Activity Log, Dictionary<string, string?> Before, string Action);
}

public sealed class PruneActivity : Command
{
    public override string Signature => "activity:prune {scope} {before} {--batch=500} {--apply}";
    public override string Description => "Preview retention before a UTC date (yyyy-MM-dd). --apply removes one batch.";
    public override async Task<int> Handle()
    {
        if (!DateTime.TryParseExact(Argument("before"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var before)
            || !int.TryParse(Option("batch"), out var limit) || limit is < 1 or > 500 || !Activity.ValidScope(Argument("scope")!)) return 1;
        TableQuery Rows() => DB.Table("activity_entries").Where("scope_key", Argument("scope")).Where("utc_ticks", "<", before.Ticks);
        if (!Flag("apply")) Info($"Matching entries: {await Rows().Count()}");
        else
        {
            var ids = await Rows().OrderBy("id").Limit(limit).Pluck("id");
            Info($"Removed entries: {(ids.Count == 0 ? 0 : await Rows().WhereIn("id", ids).Delete())}");
        }
        return 0;
    }
}
