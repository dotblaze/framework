[assembly: DotBlaze.DotBlazePackage]
namespace DotBlaze.Workflow;

[Migration("2026_12_22_000001_workflow")]
public sealed class WorkflowMigration : Migration
{
    public override void Up()
    {
        Schema.Create("workflow_items", t =>
        {
            t.Id(); t.String("tenant", 96); t.String("subject"); t.String("applicant"); t.String("stage"); t.BigInteger("revision");
            t.Unique("tenant", "subject");
        });
        Schema.Create("workflow_history", t =>
        {
            t.Id(); t.BigInteger("item_id"); t.BigInteger("revision"); t.String("actor"); t.String("operation");
            t.String("stage"); t.Text("reason"); t.BigInteger("occurred");
            t.Unique("item_id", "revision");
        });
    }
    public override void Down() { Schema.DropIfExists("workflow_history"); Schema.DropIfExists("workflow_items"); }
}

public sealed class WorkItem
{
    public long Id { get; set; }
    public string Subject { get; set; } = "";
    public string Applicant { get; set; } = "";
    public string Stage { get; set; } = "";
    public long Revision { get; set; }
}

public sealed record Transition(string From, string Action, string To, Func<WorkItem, string, Task<bool>> Allowed);
public sealed class StaleDecision() : InvalidOperationException("Decision already recorded. Reload the current state.");

public sealed class Process(string tenant, IReadOnlyList<Transition> rules, Func<WorkItem, Task>? notify = null)
{
    TableQuery Items() => DB.Table("workflow_items").Where("tenant", tenant);
    public Task<WorkItem?> Find(string subject) => Items().Where("subject", subject).First<WorkItem>();
    public Task Start(string subject, string applicant) => DB.Table("workflow_items").Insert(
        new { tenant, subject, applicant, stage = "draft", revision = 1L });

    public async Task<List<Transition>> Available(WorkItem item, string actor)
    {
        List<Transition> allowed = [];
        foreach (var rule in rules.Where(r => r.From == item.Stage))
            if (await rule.Allowed(item, actor)) allowed.Add(rule);
        return allowed;
    }

    public Task Move(string subject, long revision, string actor, string action, string reason) => DB.Transaction(async () =>
    {
        var item = await Find(subject) ?? throw new AuthorizationException();
        if (revision != item.Revision) throw new StaleDecision();
        var rule = (await Available(item, actor)).SingleOrDefault(r => r.Action == action) ?? throw new AuthorizationException();
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 1000) throw new ArgumentException("Provide a reason.");
        item.Revision++;
        item.Stage = rule.To;
        if (await Items().Where("id", item.Id).Where("revision", revision)
            .Update(new { revision = item.Revision, stage = item.Stage }) != 1) throw new StaleDecision();
        await DB.Table("workflow_history").Insert(new { item_id = item.Id, revision = item.Revision, actor,
            operation = action, stage = item.Stage, reason, occurred = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });
        if (notify != null) await DB.AfterCommit(() => notify(item));
    });
}
