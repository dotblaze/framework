[assembly: DotBlaze.DotBlazePackage]
namespace DotBlaze.Automation;

[Migration("2026_12_22_000007_automation")]
public sealed class AutomationMigration : Migration
{
    public override void Up() => Schema.Create("automation_steps", t =>
    {
        t.Id(); t.String("scope", 96); t.String("event_id", 96); t.String("step", 96);
        t.Unique("scope", "event_id", "step");
    });
    public override void Down() => Schema.DropIfExists("automation_steps");
}

[Migration("2026_12_24_000001_automation_attempts")]
public sealed class AttemptMigration : Migration
{
    public override void Up() => Schema.Create("automation_attempts", t =>
    {
        t.Id(); t.String("scope", 96); t.String("event_id", 96); t.String("step", 96);
        t.String("outcome", 16); t.BigInteger("occurred");
        t.Index("scope", "event_id");
    });
    public override void Down() => Schema.DropIfExists("automation_attempts");
}

public sealed class Attempt
{
    public string Step { get; set; } = "";
    public string Outcome { get; set; } = "";
    public long Occurred { get; set; }
}

public sealed class Triggers<T>
{
    readonly Dictionary<string, Func<string, T, Task<List<string>>>> handlers = new();
    public void Register(string trigger, Func<string, T, Task<List<string>>> run) => handlers.Add(trigger, run);
    public Task<List<string>> Fire(string trigger, string eventId, T input) =>
        handlers.TryGetValue(trigger, out var run) ? run(eventId, input) : throw new ArgumentException("Unknown trigger.");
}

public sealed record Step<T>(string Name, Func<T, bool> When, Func<T, Task> Execute);

// All input types share the same call chain within an async execution.
internal sealed record RecipeFrame(string Scope, RecipeFrame? Parent)
{
    internal static readonly AsyncLocal<RecipeFrame?> Active = new();
}

/// <summary>Steps must write to the same DB transaction or enqueue in a transactional outbox.</summary>
public sealed class Recipe<T>(string scope, params Step<T>[] steps)
{
    public Task<List<Attempt>> History(string eventId) => DB.Table("automation_attempts")
        .Where("scope", scope).Where("event_id", eventId).OrderBy("id").Get<Attempt>();

    Task Record(string eventId, string step, string outcome) => DB.Table("automation_attempts").Insert(new
        { scope, event_id = eventId, step, outcome, occurred = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
    public async Task<List<string>> Run(string eventId, T value, bool simulate = false)
    {
        var depth = 0;
        var parent = RecipeFrame.Active.Value;
        for (var frame = parent; frame != null; frame = frame.Parent)
            if (frame.Scope == scope || ++depth >= 8) throw new InvalidOperationException("Recursive automation.");
        if (steps.Length > 32 || steps.Select(s => s.Name).Distinct().Count() != steps.Length)
            throw new InvalidOperationException("Recursive or invalid automation.");
        var result = new List<string>();
        RecipeFrame.Active.Value = new(scope, parent);
        try
        {
            foreach (var step in steps.Where(s => s.When(value)))
            {
                if (simulate) { result.Add(step.Name); continue; }
                try
                {
                    await DB.Transaction(async () =>
                    {
                        if (await DB.Table("automation_steps").Where("scope", scope).Where("event_id", eventId).Where("step", step.Name).Exists()) return;
                        await DB.Table("automation_steps").Insert(new { scope, event_id = eventId, step = step.Name });
                        await step.Execute(value);
                        await Record(eventId, step.Name, "completed");
                        result.Add(step.Name);
                    });
                }
                catch
                {
                    // When a caller owns the transaction its rollback would erase the failure.
                    if (DB.Connection().Context.Database.CurrentTransaction != null)
                        DB.Connection().OnRollback(() => Record(eventId, step.Name, "failed"));
                    else await Record(eventId, step.Name, "failed");
                    throw;
                }
            }
            return result;
        }
        finally { RecipeFrame.Active.Value = parent; }
    }
}
