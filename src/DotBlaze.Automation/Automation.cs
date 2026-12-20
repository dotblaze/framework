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

public sealed record Step<T>(string Name, Func<T, bool> When, Func<T, Task> Execute);
/// <summary>Steps must write to the same DB transaction or enqueue in a transactional outbox.</summary>
public sealed class Recipe<T>(string scope, params Step<T>[] steps)
{
    static readonly AsyncLocal<int> Depth = new();
    public async Task<List<string>> Run(string eventId, T value, bool simulate = false)
    {
        if (Depth.Value >= 8 || steps.Length > 32 || steps.Select(s => s.Name).Distinct().Count() != steps.Length)
            throw new InvalidOperationException("Recursive or invalid automation.");
        var result = new List<string>();
        Depth.Value++;
        try
        {
            foreach (var step in steps.Where(s => s.When(value)))
            {
                if (simulate) { result.Add(step.Name); continue; }
                await DB.Transaction(async () =>
                {
                    if (await DB.Table("automation_steps").Where("scope", scope).Where("event_id", eventId).Where("step", step.Name).Exists()) return;
                    await DB.Table("automation_steps").Insert(new { scope, event_id = eventId, step = step.Name });
                    await step.Execute(value);
                    result.Add(step.Name);
                });
            }
            return result;
        }
        finally { Depth.Value--; }
    }
}
